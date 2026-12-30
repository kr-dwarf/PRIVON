using System.Diagnostics;
using System.Reflection;
using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Windows;

namespace Privon.App.Tests;

// Phase 3B STEP26 -- ClipboardDecisionActionResolver regression: decision-time revalidation
// (Phase 3B STEP22 audit's frozen contract), per-item runtime choice application, Level3 two-step
// confirmation, and the final overlay/write/commit/grant sequence (Phase 3B STEP24/STEP24.1
// audits' frozen model). Uses the REAL ClipboardPrivacyProcessor -- backed by the REAL
// DetectionPipeline.CreateDefault() and REAL ExceptionTrustedEvaluator/CandidatePolicyEvaluator/
// AliasAssigner/AliasReplacer -- and the REAL ClipboardDecisionScope/ClipboardOperationGate; only
// the trust/exception PROVIDER and the lifecycle/target/transport seams are hand-written fakes,
// matching the same "prove the real integration boundary, not a fabricated stand-in" discipline
// already established for ClipboardPrivacyProcessorTests.cs.
public class ClipboardDecisionActionResolverTests
{
    // BUG-004 Gate 2G: migrated to carry the approved current-product package identity, and to
    // exactly match FakeForegroundTargetCapture's own (likewise migrated) default -- this constant
    // represents "the officially supported target" and is asserted, at line ~808, against whatever
    // FakeForegroundTargetCapture.Capture() actually returned; NotChatGpt below is a negative
    // fixture and is intentionally left untouched.
    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");
    private static readonly ForegroundTargetSnapshot NotChatGpt = new(IsResolved: true, ProcessId: 9999, ProcessName: "notepad");

    private const string Level1Text = "37.5665,126.9780"; // GPS, order-unambiguous bare pair -> Level1/Medium
    private const string Level3Text = "901231-1234567"; // synthetic RRN -> Level3, always NeedsDecision
    private const string ProtectPhoneText = "연락처 010-1234-5678"; // Level2 phone -> base Protect
    private const string NoPiiText = "오늘 날씨가 좋네요";
    private const string DifferentRawText = "완전히 다른 텍스트입니다";

    // A deliberately-throwing real IDetector -- the smallest seam that proves ERROR_BOUNDARY for
    // an unexpected Detection-layer failure, matching ClipboardPrivacyProcessorTests's own
    // ThrowingDetector precedent -- only Privon.Detection's own public IDetector is needed.
    private sealed class ThrowingDetector : IDetector
    {
        public string Name => "ThrowingDetector";
        public PiiType PiiType => PiiType.Secret;
        // D3B0-A A.9 §6 -- the three new abstract IDetector members. Synthetic identity:
        // NOT one of the nine frozen D2.2 contract IDs, and a rank outside the frozen
        // 10..360 band so it can never collide with a registered detector. Ready, because
        // this double is a pipeline INPUT and is never registered in a DetectorRegistry.
        public DetectorId Id { get; } = DetectorId.Create("test.app_resolver_throwing");

        public int ResolutionRank => 900001;

        public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

        public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context) =>
            throw new InvalidOperationException("synthetic detector failure for ClipboardDecisionActionResolver test");
    }

    private static ClipboardTextSnapshot Snapshot(string text, uint sequence = 1, bool reliable = true) =>
        new(SequenceNumber: sequence, HasReliableSequence: reliable, Text: text);

    private static DetectionCandidate DiscoverCandidate(string rawText, PiiType expectedType, RiskLevel expectedLevel)
    {
        var probe = DetectionPipeline.CreateDefault().Detect(rawText);
        var candidate = Assert.Single(probe.Candidates);
        Assert.Equal(expectedType, candidate.PiiType);
        Assert.Equal(expectedLevel, candidate.RiskLevel);
        return candidate;
    }

    private static CanonicalValue DiscoverCanonical(string rawText, PiiType expectedType, RiskLevel expectedLevel) =>
        CanonicalAssert.Present(DiscoverCandidate(rawText, expectedType, expectedLevel));

    // The item carries the detector id the REAL detector stamped, exactly as ClipboardPrivacyProcessor builds it (0.4.0: a grant is bound
    // to {revision, detectorId, canonical}).
    private static ClipboardDecisionItem MakeLevel1Item(string text = Level1Text)
    {
        var candidate = DiscoverCandidate(text, PiiType.GpsCoordinate, RiskLevel.Level1);
        return new(CanonicalAssert.Present(candidate), RiskLevel.Level1, candidate.DetectorId);
    }

    private static ClipboardDecisionItem MakeLevel3Item(string text = Level3Text)
    {
        var candidate = DiscoverCandidate(text, PiiType.ResidentRegistrationNumber, RiskLevel.Level3);
        return new(CanonicalAssert.Present(candidate), RiskLevel.Level3, candidate.DetectorId);
    }

    private static ClipboardDecisionScope CreateScope(string sourceText, params ClipboardDecisionItem[] items) =>
        CreateScope(sourceText, generation: 0, items);

    private static ClipboardDecisionScope CreateScope(string sourceText, long generation, params ClipboardDecisionItem[] items)
    {
        var tracker = new RevisionTracker();
        var stamp = tracker.Observe(sourceText);
        return new ClipboardDecisionScope(tracker, stamp, items, generation);
    }

    private static void SetSuccessfulRead(FakeClipboardReadTransport transport, string text, uint sequence = 1, bool reliable = true) =>
        transport.NextReadResult = ClipboardTextReadResult.Success(Snapshot(text, sequence, reliable));

    private static (ClipboardDecisionActionResolver Resolver, FakeClipboardDecisionScopeLifecycle Lifecycle,
        FakeForegroundTargetCapture TargetCapture, FakeClipboardReadTransport ReadTransport,
        FakeClipboardWriteTransport WriteTransport, ClipboardOperationGate Gate) CreateResolver(
        ITrustExceptionProvider? trustProvider = null)
    {
        var (resolver, lifecycle, targetCapture, readTransport, writeTransport, gate) =
            CreateResolverOverFakes(trustProvider);
        return (resolver, lifecycle, targetCapture, readTransport, writeTransport, gate);
    }

    // The innermost helper: constructs the resolver over the fakes.
    private static (ClipboardDecisionActionResolver Resolver, FakeClipboardDecisionScopeLifecycle Lifecycle,
        FakeForegroundTargetCapture TargetCapture, FakeClipboardReadTransport ReadTransport,
        FakeClipboardWriteTransport WriteTransport, ClipboardOperationGate Gate) CreateResolverOverFakes(
        ITrustExceptionProvider? trustProvider = null)
    {
        var lifecycle = new FakeClipboardDecisionScopeLifecycle();
        var targetCapture = new FakeForegroundTargetCapture();
        var readTransport = new FakeClipboardReadTransport();
        var writeTransport = new FakeClipboardWriteTransport();
        var gate = new ClipboardOperationGate();
        var processor = new ClipboardPrivacyProcessor(trustProvider ?? new FakeTrustExceptionProvider());
        var resolver = new ClipboardDecisionActionResolver(
            gate, lifecycle, targetCapture, readTransport, writeTransport, processor);
        return (resolver, lifecycle, targetCapture, readTransport, writeTransport, gate);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition was not met within the timeout.");
            await Task.Delay(10);
        }
    }

    // ==================================================================
    // AO. REVALIDATION
    // ==================================================================

    // ---- 1. inactive original scope -> Stale ----
    [Fact]
    public async Task InactiveOriginalScope_ReturnsStale()
    {
        var (resolver, lifecycle, targetCapture, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        lifecycle.DefaultIsActiveResult = false;

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.Equal(0, targetCapture.CaptureCallCount);
        Assert.DoesNotContain(nameof(FakeClipboardReadTransport.ReadTextSnapshotAsync), readTransport.CallLog);
    }

    // ---- 2. committed scope -> Stale ----
    [Fact]
    public async Task CommittedScope_ReturnsStale()
    {
        var (resolver, _, _, _, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        scope.ApplyIntent(item, ClipboardDecisionIntent.BypassOnce);
        scope.CommitResolved(scope.InitialStamp);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 3. foreign item -> Stale, no capture ----
    [Fact]
    public async Task ForeignItem_ReturnsStale_NoCapture()
    {
        var (resolver, _, targetCapture, _, _, _) = CreateResolver();
        var scopeItem = MakeLevel1Item(Level1Text);
        var foreignItem = MakeLevel3Item(Level3Text);
        var scope = CreateScope(Level1Text, scopeItem);

        var result = await resolver.ResolveAsync(scope, foreignItem, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.Equal(0, targetCapture.CaptureCallCount);
    }

    // ---- 4. unsupported current target -> Stale, no read ----
    [Fact]
    public async Task UnsupportedCurrentTarget_ReturnsStale_NoRead()
    {
        var (resolver, _, targetCapture, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        targetCapture.SnapshotToReturn = NotChatGpt;

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.DoesNotContain(nameof(FakeClipboardReadTransport.ReadTextSnapshotAsync), readTransport.CallLog);
    }

    // ---- 5. guarded read failure -> Stale ----
    [Fact]
    public async Task GuardedReadFailure_ReturnsStale()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        readTransport.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 6. notification during guarded read -> Stale ----
    [Fact]
    public async Task NotificationDuringGuardedRead_ReturnsStale()
    {
        var (resolver, lifecycle, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        readTransport.HoldReadsUntilReleased = true;
        lifecycle.EnqueueIsActiveResult(true); // H (initial)
        lifecycle.EnqueueIsActiveResult(false); // K (post-read) -- a notification arrived while the read was in flight

        var resolveTask = resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);
        await WaitUntilAsync(() => readTransport.PendingHeldReadCount > 0);
        readTransport.ReleaseNextRead(ClipboardTextReadResult.Success(Snapshot(Level1Text)));

        var result = await resolveTask.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 8. A -> B -> A never revives the old action ----
    [Fact]
    public async Task AtoBtoA_NeverRevivesOldAction()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item(Level1Text);
        var scope = CreateScope(Level1Text, item);

        SetSuccessfulRead(readTransport, DifferentRawText); // B
        var firstResult = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.Stale, firstResult.Outcome);

        SetSuccessfulRead(readTransport, Level1Text); // back to A
        var secondResult = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, secondResult.Outcome);
    }

    // ---- 8a. 0.4.1 closeout, P0 candidate "Protect All wrote an unrelated earlier protected text" ----
    // The clipboard now holds an EARLIER protected output (placeholders, no personal information) instead of the text the
    // decision was shown for. Pressing Protect All must be Stale: nothing is written and nothing is committed.
    [Fact]
    public async Task ClipboardReplacedByAnEarlierProtectedOutput_BeforeProtect_ReturnsStale_NoWriteNoCommit()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        const string earlierProtectedOutput = "연락처 [전화번호1] 주민번호 [주민등록번호1]";
        SetSuccessfulRead(readTransport, earlierProtectedOutput, sequence: 7);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 8);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
        Assert.False(scope.Committed);
    }

    // ---- 8b. the written text is a pure function of the CURRENT clipboard text ----
    // A scope that already protected one text (committed) must not influence the next scope: the second write contains
    // only the protection of the second text, never the first protected output, and no raw value of the second text.
    [Fact]
    public async Task ProtectAfterAnEarlierCommittedProtect_WritesOnlyTheProtectionOfTheCurrentText()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();

        var firstItem = MakeLevel3Item();
        var firstScope = CreateScope(Level3Text, firstItem);
        SetSuccessfulRead(readTransport, Level3Text, sequence: 1);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);
        var first = await resolver.ResolveAsync(firstScope, firstItem, ClipboardDecisionIntent.Protect);
        Assert.Equal(ClipboardDecisionActionOutcome.Applied, first.Outcome);
        Assert.True(first.ScopeCommitted);
        var firstOutput = Assert.Single(writeTransport.ReceivedReplacementTexts);

        var secondItem = MakeLevel1Item();
        var secondScope = CreateScope(Level1Text, secondItem);
        SetSuccessfulRead(readTransport, Level1Text, sequence: 3);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 4);
        var second = await resolver.ResolveAsync(secondScope, secondItem, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, second.Outcome);
        Assert.Equal(2, writeTransport.CallCount);
        var secondOutput = writeTransport.ReceivedReplacementTexts[1];
        Assert.Equal(3u, writeTransport.ReceivedSequences[1]);   // the guard sequence is the one just read, not an earlier one
        Assert.NotEqual(firstOutput, secondOutput);
        Assert.DoesNotContain(firstOutput, secondOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("37.5665", secondOutput, StringComparison.Ordinal);
        Assert.DoesNotContain("126.9780", secondOutput, StringComparison.Ordinal);
    }

    // ---- 9. requested item missing from the fresh plan -> Stale ----
    [Fact]
    public async Task RequestedItemMissingFromFreshPlan_ReturnsStale()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel3Item(Level3Text);
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, NoPiiText); // nothing detectable anymore

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 10. fresh plan contains a new, unexpected NeedsDecision item -> Stale ----
    [Fact]
    public async Task FreshPlanContainsExtraNeedsDecisionItem_ReturnsStale()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var combinedText = $"{Level3Text} {Level1Text}";
        var item = MakeLevel3Item(Level3Text);
        // scope's own plan only ever covered the RRN -- the original attempt was constructed from
        // just that text, before the GPS pair was ever part of the composition.
        var scope = CreateScope(combinedText, item);
        SetSuccessfulRead(readTransport, combinedText);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 11. fresh plan lost a sibling item (a trust/exception change dropped it to Bypass) -> Stale ----
    [Fact]
    public async Task PolicyChangeDropsSiblingFromNeedsDecision_ReturnsStale()
    {
        var level1Canonical = DiscoverCanonical(Level1Text, PiiType.GpsCoordinate, RiskLevel.Level1);
        var trustSnapshot = new TrustExceptionSnapshot(
            trustedPublic: [],
            exceptions: [new AmbiguousExceptionValue(PiiType.GpsCoordinate, level1Canonical)]);
        var (resolver, _, _, readTransport, _, _) = CreateResolver(new FakeTrustExceptionProvider(trustSnapshot));

        var level1Item = new ClipboardDecisionItem(level1Canonical, RiskLevel.Level1, MakeLevel1Item().DetectorId);
        var level3Item = MakeLevel3Item(Level3Text);
        var combinedText = $"{Level1Text} {Level3Text}";
        var scope = CreateScope(combinedText, level1Item, level3Item);
        SetSuccessfulRead(readTransport, combinedText);

        var result = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 12. same canonical, but a mismatched RiskLevel -> exact-tuple mismatch -> Stale ----
    [Fact]
    public async Task SameCanonicalDifferentRiskLevel_ReturnsStale()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var canonical = DiscoverCanonical(Level3Text, PiiType.ResidentRegistrationNumber, RiskLevel.Level3);
        var mismatchedItem = new ClipboardDecisionItem(canonical, RiskLevel.Level1, MakeLevel3Item().DetectorId); // wrong RiskLevel, on purpose
        var scope = CreateScope(Level3Text, mismatchedItem);
        SetSuccessfulRead(readTransport, Level3Text);

        var result = await resolver.ResolveAsync(scope, mismatchedItem, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 13. a policy/trust change resolves the ENTIRE original plan away -> Stale ----
    [Fact]
    public async Task PolicyChangeResolvesEntireOriginalPlan_ReturnsStale()
    {
        var level1Canonical = DiscoverCanonical(Level1Text, PiiType.GpsCoordinate, RiskLevel.Level1);
        var trustSnapshot = new TrustExceptionSnapshot(
            trustedPublic: [],
            exceptions: [new AmbiguousExceptionValue(PiiType.GpsCoordinate, level1Canonical)]);
        var (resolver, _, _, readTransport, _, _) = CreateResolver(new FakeTrustExceptionProvider(trustSnapshot));

        var level1Item = new ClipboardDecisionItem(level1Canonical, RiskLevel.Level1, MakeLevel1Item().DetectorId);
        var scope = CreateScope(Level1Text, level1Item);
        SetSuccessfulRead(readTransport, Level1Text);

        var result = await resolver.ResolveAsync(scope, level1Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
    }

    // ---- 14. revalidation never republishes a scope -- TryPublish/Reset are never called ----
    [Fact]
    public async Task Revalidation_DoesNotRepublishScope()
    {
        var (resolver, lifecycle, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);

        await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(0, lifecycle.TryPublishCallCount);
        Assert.Equal(0, lifecycle.ResetCallCount);
    }

    // ---- 15. exactly one real privacy evaluation per action ----
    [Fact]
    public async Task OnlyOneRealEvaluationPerAction()
    {
        var trustProvider = new FakeTrustExceptionProvider();
        var (resolver, _, _, readTransport, _, _) = CreateResolver(trustProvider);
        var item = MakeLevel3Item(Level3Text);
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, Level3Text);

        await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(1, trustProvider.LoadCount);
    }

    // ==================================================================
    // AP. CHOICES
    // ==================================================================

    // ---- 1. Level1 Protect -> Applied, write occurs ----
    [Fact]
    public async Task Level1_Protect_Applied_WriteOccurs()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.True(result.ScopeCommitted);
        Assert.Equal(1, writeTransport.CallCount);
    }

    // ---- 2. Level1 BypassOnce -> Applied, no write, grant created ----
    [Fact]
    public async Task Level1_BypassOnce_Applied_NoWrite_GrantCreated()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.True(result.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
        Assert.True(scope.HasBypassGrant(scope.InitialStamp, item.DetectorId, item.Canonical));
    }

    // ---- 3. Level3 first BypassOnce -> AwaitingSecondConfirmation, no write/grant/commit ----
    [Fact]
    public async Task Level3_FirstBypassOnce_ReturnsAwaitingSecondConfirmation()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel3Item();
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, Level3Text);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
        Assert.False(scope.Committed);
        Assert.Equal(ClipboardRuntimeItemChoice.AwaitingLevel3Confirmation, scope.GetChoice(item));
    }

    // ---- 4. Level3 second, fully-revalidated BypassOnce -> final Applied ----
    [Fact]
    public async Task Level3_SecondBypassOnce_AfterFullRevalidation_FinalApplied()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel3Item();
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, Level3Text);

        var first = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, first.Outcome);

        SetSuccessfulRead(readTransport, Level3Text); // a brand-new, fully independent revalidation
        var second = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, second.Outcome);
        Assert.False(second.ClipboardMutated);
        Assert.True(second.ScopeCommitted);
        Assert.True(scope.HasBypassGrant(scope.InitialStamp, item.DetectorId, item.Canonical));
    }

    // ---- 5. a notification between the two Level3 clicks -> the second click is Stale ----
    [Fact]
    public async Task Level3_NotificationBetweenClicks_SecondClickStale()
    {
        var (resolver, lifecycle, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel3Item();
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, Level3Text);

        var first = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, first.Outcome);

        lifecycle.DefaultIsActiveResult = false; // a new clipboard notification superseded this scope

        var second = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, second.Outcome);
        Assert.Equal(ClipboardRuntimeItemChoice.AwaitingLevel3Confirmation, scope.GetChoice(item));
    }

    // ---- 6. Level3 Awaiting -> Protect switches straight to final Protect ----
    [Fact]
    public async Task Level3_AwaitingThenProtect_FinalProtect_Applied()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel3Item();
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, Level3Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        var first = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, first.Outcome);

        SetSuccessfulRead(readTransport, Level3Text);
        var second = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, second.Outcome);
        Assert.True(second.ClipboardMutated);
        Assert.True(second.ScopeCommitted);
        Assert.Equal(ClipboardRuntimeItemChoice.Protect, scope.GetChoice(item));
    }

    // ---- 7/8. multi-item, one choice resolved -> Applied but not committed; zero write/grant ----
    [Fact]
    public async Task MultiItem_OneChoiceResolved_Applied_ButNotCommitted_NoWriteNoGrant()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var level1Item = MakeLevel1Item(Level1Text);
        var level3Item = MakeLevel3Item(Level3Text);
        var combinedText = $"{Level1Text} {Level3Text}";
        var scope = CreateScope(combinedText, level1Item, level3Item);
        SetSuccessfulRead(readTransport, combinedText);

        var result = await resolver.ResolveAsync(scope, level1Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
        Assert.False(scope.Committed);
        Assert.Equal(ClipboardRuntimeItemChoice.BypassOnce, scope.GetChoice(level1Item));
        Assert.Equal(ClipboardRuntimeItemChoice.Unresolved, scope.GetChoice(level3Item));
        Assert.False(scope.HasBypassGrant(scope.InitialStamp, level1Item.DetectorId, level1Item.Canonical));
    }

    // ---- 9. choice mutation followed by lifecycle invalidation BEFORE the post-mutation check
    // (STEP24.1 linearization) -> Stale, even though the mutation happened on the (now detached)
    // scope object itself ----
    [Fact]
    public async Task ChoiceMutation_ThenInvalidationBeforePostCheck_ReturnsStale()
    {
        var (resolver, lifecycle, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(false); // S -- the linearization point observes invalidation

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.Equal(ClipboardRuntimeItemChoice.BypassOnce, scope.GetChoice(item));
        Assert.False(scope.Committed);
    }

    // ---- Phase 3C STEP38 (item 27) -- session-lock-flavored regression: a real Windows session
    // lock is, from IClipboardDecisionScopeLifecycle's own perspective, indistinguishable from any
    // other event that makes IsActive(scope) false (Phase 3C STEP37.1's RESET_GENERATION_PROOF --
    // ClipboardDecisionScopeLifecycle.Reset() and AdvanceOnClipboardNotification() perform the
    // IDENTICAL `_generation++; _activeScope = null;` critical section). This test names that
    // scenario explicitly at the resolver's own final linearization checkpoint (AH, immediately
    // before CommitResolved) -- a lock firing there means the pre-lock scope can never be finalized
    // as current, exactly like every other checkpoint above. No resolver-specific session-lock code
    // exists or is needed (frozen, Phase 3C STEP38 instruction). ----
    [Fact]
    public async Task SessionLockFlavored_SimulatedResetAtFinalCheckpoint_PreLockScopeCannotFinalizeAsCurrent()
    {
        var (resolver, lifecycle, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(false); // AA-pre (all-Bypass path's own final commit checkpoint) -- simulated session lock Reset() lands here

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.False(scope.Committed);
        Assert.False(scope.HasBypassGrant(scope.InitialStamp, item.DetectorId, item.Canonical));
    }

    // ==================================================================
    // AQ. FINAL COMMIT
    // ==================================================================

    // ---- 1. all runtime Bypass + zero base Protect -> no write, committed against currentStamp,
    // grants created ----
    [Fact]
    public async Task AllBypass_NoBaseProtect_NoWrite_CommittedAgainstCurrentStamp_GrantsCreated()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var level1Item = MakeLevel1Item(Level1Text);
        var level3Item = MakeLevel3Item(Level3Text);
        var combinedText = $"{Level1Text} {Level3Text}";
        var scope = CreateScope(combinedText, level1Item, level3Item);
        SetSuccessfulRead(readTransport, combinedText);

        // level1Item (Level1) finalizes in one BypassOnce; level3Item (Level3) needs two.
        await resolver.ResolveAsync(scope, level1Item, ClipboardDecisionIntent.BypassOnce);
        SetSuccessfulRead(readTransport, combinedText);
        var awaiting = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, awaiting.Outcome);
        SetSuccessfulRead(readTransport, combinedText);
        var final = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, final.Outcome);
        Assert.False(final.ClipboardMutated);
        Assert.True(final.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
        Assert.True(scope.HasBypassGrant(scope.InitialStamp, level1Item.DetectorId, level1Item.Canonical));
        Assert.True(scope.HasBypassGrant(scope.InitialStamp, level3Item.DetectorId, level3Item.Canonical));
    }

    // ---- 2. runtime Bypass but an existing BASE Protect candidate is present in the same text ->
    // a write is still required ----
    [Fact]
    public async Task RuntimeAllBypass_ButBaseProtectPresent_WriteStillRequired()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var combinedText = $"{Level3Text} {ProtectPhoneText}";
        var level3Item = MakeLevel3Item(Level3Text);
        var scope = CreateScope(combinedText, level3Item);
        SetSuccessfulRead(readTransport, combinedText);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        var first = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, first.Outcome);
        SetSuccessfulRead(readTransport, combinedText);
        var result = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.True(result.ScopeCommitted);
        Assert.Equal(1, writeTransport.CallCount);
        // grant #6: no pre-write grant exists -- the runtime-Bypass item's grant is bound to the
        // post-write revision, never the scope's own InitialStamp.
        Assert.False(scope.HasBypassGrant(scope.InitialStamp, level3Item.DetectorId, level3Item.Canonical));
    }

    // ---- 3. all Protect -> aliased replacement, write once, committed, zero bypass grants ----
    [Fact]
    public async Task AllProtect_WriteOnce_Committed_ZeroGrants()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.Equal(1, writeTransport.CallCount);
        Assert.NotEqual(Level1Text, writeTransport.ReceivedReplacementTexts[0]);
        Assert.False(scope.HasBypassGrant(scope.InitialStamp, item.DetectorId, item.Canonical));
    }

    // ---- 4. mixed runtime Protect + Bypass -> Protect aliased, Bypass raw remains, post-write
    // grant minted only for the Bypass item ----
    [Fact]
    public async Task MixedRuntimeProtectAndBypass_ProtectAliased_BypassRawRemains_GrantForBypassOnly()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var level1Item = MakeLevel1Item(Level1Text); // will end up Protect
        var level3Item = MakeLevel3Item(Level3Text); // will end up BypassOnce, after two steps
        var combinedText = $"{Level1Text} {Level3Text}";
        var scope = CreateScope(combinedText, level1Item, level3Item);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        SetSuccessfulRead(readTransport, combinedText);
        var step1 = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, step1.Outcome);

        SetSuccessfulRead(readTransport, combinedText);
        var step2 = await resolver.ResolveAsync(scope, level1Item, ClipboardDecisionIntent.Protect);
        Assert.Equal(ClipboardDecisionActionOutcome.Applied, step2.Outcome);
        Assert.False(step2.ScopeCommitted); // level3Item is still Awaiting

        SetSuccessfulRead(readTransport, combinedText);
        var step3 = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, step3.Outcome);
        Assert.True(step3.ClipboardMutated);
        Assert.True(step3.ScopeCommitted);
        Assert.Equal(1, writeTransport.CallCount);
        var replacement = writeTransport.ReceivedReplacementTexts[0];
        Assert.Contains(Level3Text, replacement); // final Bypass -> left raw
        Assert.DoesNotContain("126.9780", replacement); // final Protect -> aliased away
        Assert.False(scope.HasBypassGrant(scope.InitialStamp, level3Item.DetectorId, level3Item.Canonical)); // grant #5/#6
    }

    // ---- 7. unreliable sequence + a required Protect -> WriteFailed, no write, no grant ----
    [Fact]
    public async Task UnreliableSequence_WithRequiredProtect_ReturnsWriteFailed_NoWriteNoGrant()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        readTransport.NextReadResult = ClipboardTextReadResult.Success(Snapshot(Level1Text, reliable: false));

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.WriteFailed, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
        Assert.False(scope.Committed);
    }

    // ---- 8. write transport returns an unmutated failure -> WriteFailed, no grant ----
    [Fact]
    public async Task WriteTransportReturnsUnmutatedFailure_ReturnsWriteFailed_NoGrant()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.SequenceChanged, mutated: false);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.WriteFailed, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.False(scope.Committed);
    }

    // ---- 9. write transport mutates but is unverified -> MutatedUnverified, no grant, no success
    // claim ----
    [Fact]
    public async Task WriteTransportReturnsMutatedButUnverified_ReturnsMutatedUnverified_NoGrant()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.ReadBackMismatch, mutated: true);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.MutatedUnverified, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.False(scope.Committed);
    }

    // ---- 10. verified write, THEN a notification arrives before the scope could be committed ->
    // Stale, but ClipboardMutated=true, ScopeCommitted=false ----
    [Fact]
    public async Task VerifiedWrite_ThenNotificationBeforeCommit_ReturnsStale_MutatedTrue_CommittedFalse()
    {
        var (resolver, lifecycle, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        // Single-item Protect flow's IsActive call order: H, K, Q, S, AC (pre-write), AG (post-write
        // fail-fast #1), AH (pre-commit fail-fast #2), AH (final linearization). The notification
        // arrives right after the verified write -- AG is the first check to observe it.
        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(true); // AC
        lifecycle.EnqueueIsActiveResult(false); // AG

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.Equal(1, writeTransport.CallCount);
        Assert.False(scope.Committed);
    }

    // ---- 10b. same scenario, but the notification arrives one check later (AH's pre-commit
    // fail-fast) -- still Stale/mutated=true/committed=false ----
    [Fact]
    public async Task VerifiedWrite_ThenNotificationJustBeforeCommit_ReturnsStale_MutatedTrue_CommittedFalse()
    {
        var (resolver, lifecycle, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(true); // AC
        lifecycle.EnqueueIsActiveResult(true); // AG
        lifecycle.EnqueueIsActiveResult(false); // AH pre-commit fail-fast

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
        Assert.False(scope.Committed);
    }

    // ---- 11. verified write + successful linearization -> Applied/mutated=true/committed=true
    // (already proven by AllProtect_WriteOnce_Committed_ZeroGrants and Level1_Protect_Applied_WriteOccurs
    // above -- restated here for direct traceability to the required test list) ----
    [Fact]
    public async Task VerifiedWrite_SuccessfulLinearization_AppliedMutatedCommitted()
    {
        var (resolver, _, _, readTransport, writeTransport, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.True(result.ScopeCommitted);
        Assert.Equal(ChatGpt, Assert.Single(writeTransport.ReceivedExpectedTargets));
    }

    // ==================================================================
    // AT. COMPOSER_VERIFICATION_HANDOFF (Phase 3C STEP33 audit, implemented Phase 3C STEP34)
    // ==================================================================

    // ---- 5. write failure -> no Publish ----
    [Fact]
    public async Task WriteFailure_NoPublish()
    {
        var (resolver, _, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.SequenceChanged, mutated: false);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.WriteFailed, result.Outcome);
    }

    // ---- 6. mutated-unverified -> no Publish ----
    [Fact]
    public async Task MutatedUnverified_NoPublish()
    {
        var (resolver, _, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.ReadBackMismatch, mutated: true);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.MutatedUnverified, result.Outcome);
    }

    // ---- 7. AwaitingSecondConfirmation -> no Publish ----
    [Fact]
    public async Task AwaitingSecondConfirmation_NoPublish()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolverOverFakes();
        var item = MakeLevel3Item();
        var scope = CreateScope(Level3Text, item);
        SetSuccessfulRead(readTransport, Level3Text);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.AwaitingSecondConfirmation, result.Outcome);
    }

    // ---- 8. sibling unresolved / Applied(false,false) -> no Publish ----
    [Fact]
    public async Task SiblingUnresolved_AppliedButNotCommitted_NoPublish()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolverOverFakes();
        var level1Item = MakeLevel1Item(Level1Text);
        var level3Item = MakeLevel3Item(Level3Text);
        var combinedText = $"{Level1Text} {Level3Text}";
        var scope = CreateScope(combinedText, level1Item, level3Item);
        SetSuccessfulRead(readTransport, combinedText);

        var result = await resolver.ResolveAsync(scope, level1Item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.False(result.ScopeCommitted);
    }

    // ---- 9. all-Bypass / no-Protect Applied(false,true) -> no Publish (nothing was ever written to
    // the clipboard, so there is nothing for a composer to be verified against) ----
    [Fact]
    public async Task AllBypass_AppliedAndCommitted_NoWrite_NoPublish()
    {
        var (resolver, _, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        Assert.True(result.ScopeCommitted);
        Assert.Equal(0, writeTransport.CallCount);
    }

    // ---- 10. AG stale after a successful physical write -> Stale(mutated:true), no Publish ----
    [Fact]
    public async Task AgStaleAfterVerifiedWrite_NoPublish()
    {
        var (resolver, lifecycle, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        // IsActive call order for a single-item Protect flow: H, K, Q, S, AC (pre-write), AG
        // (post-write fail-fast #1), AH (pre-commit fail-fast #2), AH (final linearization). The
        // notification lands right after the verified write -- AG is the first check to see it.
        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(true); // AC
        lifecycle.EnqueueIsActiveResult(false); // AG

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(scope.Committed);
    }

    // ---- 11. AH-pre stale (notification lands after ObserveCurrent, before CommitResolved) ->
    // Stale(mutated:true), no Publish ----
    [Fact]
    public async Task AhPreStaleBeforeCommit_NoPublish()
    {
        var (resolver, lifecycle, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(true); // AC
        lifecycle.EnqueueIsActiveResult(true); // AG
        lifecycle.EnqueueIsActiveResult(false); // AH pre-commit fail-fast

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(scope.Committed);
    }

    // ---- 12. AH-post stale AFTER CommitResolved already ran -- the critical linearization race:
    // scope.Committed is already true (STALE_OBJECT_MUTATION_POLICY -- the mutation lands on the
    // now-detached scope) yet the resolver still reports Stale and must NOT publish ----
    [Fact]
    public async Task AhPostStaleAfterCommitResolved_ScopeCommittedButNoPublish()
    {
        var (resolver, lifecycle, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(true); // AC
        lifecycle.EnqueueIsActiveResult(true); // AG
        lifecycle.EnqueueIsActiveResult(true); // AH pre-commit fail-fast
        lifecycle.EnqueueIsActiveResult(false); // AH-post -- the load-bearing linearization check

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted); // the REPORTED result, not the scope's own raw state
        Assert.True(scope.Committed); // but CommitResolved DID already run, on the now-detached scope
    }

    // ---- 15. mixed Protect + Bypass final replacement -- the exact final string (raw Bypass
    // spans still present, Protect spans aliased away) is handed off unchanged, never recomputed,
    // never classified/rejected as PII-bearing ----
    [Fact]
    public async Task MixedProtectAndBypass_WritesTheFinalReplacementText()
    {
        var (resolver, _, _, readTransport, writeTransport, _) =
            CreateResolverOverFakes();
        var level1Item = MakeLevel1Item(Level1Text); // will end up Protect
        var level3Item = MakeLevel3Item(Level3Text); // will end up BypassOnce, after two steps
        var combinedText = $"{Level1Text} {Level3Text}";
        var scope = CreateScope(combinedText, level1Item, level3Item);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        SetSuccessfulRead(readTransport, combinedText);
        await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce); // -> Awaiting

        SetSuccessfulRead(readTransport, combinedText);
        await resolver.ResolveAsync(scope, level1Item, ClipboardDecisionIntent.Protect); // -> Applied, not committed

        SetSuccessfulRead(readTransport, combinedText);
        var final = await resolver.ResolveAsync(scope, level3Item, ClipboardDecisionIntent.BypassOnce); // -> final commit + write

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, final.Outcome);
        var written = writeTransport.ReceivedReplacementTexts[0];
        Assert.Contains(Level3Text, written); // final Bypass -> left raw, still present
        Assert.DoesNotContain("126.9780", written); // final Protect -> aliased away
    }

    // ==================================================================
    // AU. GENERATION_REBIND
    // ==================================================================

    // ---- resolver depends on no fresh-generation-read seam of any kind -- already enforced
    // structurally by Resolver_HasOnlyTheExpectedNarrowDependencyFields's forbidden-type list
    // (IClipboardGenerationSnapshot), restated here as its own focused, directly-named test ----
    [Fact]
    public void Resolver_HasNoGenerationSnapshotField()
    {
        var fields = typeof(ClipboardDecisionActionResolver).GetFields(BindingFlags.NonPublic | BindingFlags.Instance);

        Assert.DoesNotContain(fields, f => f.FieldType == typeof(IClipboardGenerationSnapshot));
    }

    // ==================================================================
    // AV. RACE_INTEGRATION (Phase 3C STEP33 audit's NOTIFICATION_RACE_ANALYSIS, case E)
    // ==================================================================

    // ==================================================================
    // AR. RESULT / ERROR
    // ==================================================================

    // ---- 1. the result type contains no sensitive values -- structural ----
    [Fact]
    public void ClipboardDecisionActionResult_HasOnlyMetadataProperties()
    {
        var properties = typeof(ClipboardDecisionActionResult).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var names = properties.Select(p => p.Name).ToArray();

        Assert.Equal(3, names.Length);
        Assert.Contains(nameof(ClipboardDecisionActionResult.Outcome), names);
        Assert.Contains(nameof(ClipboardDecisionActionResult.ClipboardMutated), names);
        Assert.Contains(nameof(ClipboardDecisionActionResult.ScopeCommitted), names);
    }

    // ---- 2. Stale can carry ClipboardMutated=true (proven above by VerifiedWrite_ThenNotification*) ----
    [Fact]
    public void StaleFactory_CanCarryClipboardMutatedTrue()
    {
        var result = ClipboardDecisionActionResult.Stale(clipboardMutated: true);
        Assert.Equal(ClipboardDecisionActionOutcome.Stale, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
    }

    // ---- 3. MutatedUnverified always carries ClipboardMutated=true ----
    [Fact]
    public void MutatedUnverifiedFactory_AlwaysSetsClipboardMutatedTrue()
    {
        var result = ClipboardDecisionActionResult.MutatedUnverified();
        Assert.Equal(ClipboardDecisionActionOutcome.MutatedUnverified, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
    }

    // ---- 4. WriteFailed's no-mutation path carries ClipboardMutated=false ----
    [Fact]
    public void WriteFailedFactory_AlwaysSetsClipboardMutatedFalse()
    {
        var result = ClipboardDecisionActionResult.WriteFailed();
        Assert.Equal(ClipboardDecisionActionOutcome.WriteFailed, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);
    }

    // ---- 5. an unexpected processor exception -> Failed, gate released afterward ----
    [Fact]
    public async Task UnexpectedProcessorException_ReturnsFailed_GateReleasedAfterward()
    {
        var lifecycle = new FakeClipboardDecisionScopeLifecycle();
        var targetCapture = new FakeForegroundTargetCapture();
        var readTransport = new FakeClipboardReadTransport();
        var writeTransport = new FakeClipboardWriteTransport();
        var gate = new ClipboardOperationGate();
        var throwingPipeline = new DetectionPipeline([new ThrowingDetector()]);
        var processor = new ClipboardPrivacyProcessor(throwingPipeline, new FakeTrustExceptionProvider());
        var resolver = new ClipboardDecisionActionResolver(
            gate, lifecycle, targetCapture, readTransport, writeTransport, processor);

        var item = MakeLevel1Item(); // the item's own identity is irrelevant -- Detect() always throws
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Failed, result.Outcome);
        Assert.False(result.ClipboardMutated);

        // The gate must have been released -- a subsequent acquisition must not hang.
        await gate.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        gate.Release();
    }

    // ---- 7. an unexpected failure discovered strictly AFTER a confirmed external write -> Failed,
    // with ClipboardMutated=true ----
    [Fact]
    public async Task UnexpectedFailureAfterConfirmedWrite_ReturnsFailed_WithClipboardMutatedTrue()
    {
        var (resolver, lifecycle, _, readTransport, writeTransport, gate) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Success(resultSequence: 2);

        lifecycle.EnqueueIsActiveResult(true); // H
        lifecycle.EnqueueIsActiveResult(true); // K
        lifecycle.EnqueueIsActiveResult(true); // Q
        lifecycle.EnqueueIsActiveResult(true); // S
        lifecycle.EnqueueIsActiveResult(true); // AC
        lifecycle.EnqueueIsActiveResult(true); // AG (post-write fail-fast #1)
        lifecycle.ThrowOnIsActiveCallNumber = 7; // AH pre-commit check
        lifecycle.ThrowOnIsActiveAtCall = new InvalidOperationException("synthetic unexpected failure");

        var result = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.Equal(ClipboardDecisionActionOutcome.Failed, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.False(result.ScopeCommitted);

        // The gate must have been released -- a subsequent acquisition must not hang.
        await gate.WaitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        gate.Release();
    }

    // ---- 8. a later resolve attempt can still acquire the gate after a prior failed attempt ----
    [Fact]
    public async Task AfterPriorFailure_LaterResolveAttempt_CanStillAcquireGate()
    {
        var (resolver, _, _, readTransport, _, _) = CreateResolver();
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        readTransport.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.NativeFailure);

        var first = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);
        Assert.Equal(ClipboardDecisionActionOutcome.Stale, first.Outcome);

        SetSuccessfulRead(readTransport, Level1Text);
        var second = await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, second.Outcome);
    }

    // ==================================================================
    // AS. STRUCTURAL
    // ==================================================================

    [Fact]
    public void ClipboardDecisionActionResolver_IsNotPublic() =>
        Assert.False(typeof(ClipboardDecisionActionResolver).IsPublic);

    [Theory]
    [InlineData(typeof(ClipboardDecisionActionResult))]
    [InlineData(typeof(ClipboardDecisionActionOutcome))]
    public void ActionResultTypes_AreNotPublic(Type type) => Assert.False(type.IsPublic);

    [Fact]
    public void Resolver_HasOnlyTheExpectedNarrowDependencyFields()
    {
        var fields = typeof(ClipboardDecisionActionResolver).GetFields(BindingFlags.NonPublic | BindingFlags.Instance);

        // Gate 031F5C -- one field added: the optional-trailing IWebClipboardAuthorizationSource?
        // dependency. 0.6.1 removed one: the composer-verification handoff.
        // PRIVON 0.4.0 DECISION_TERMINAL_STATUS -- one field added: the optional-trailing
        // IClipboardDiagnosticRecorder (the coordinator's own existing event seam), so a decision's terminal
        // fact can reach the opt-in protection-status tracker.
        Assert.Equal(8, fields.Length);

        var forbiddenTypeNames = new HashSet<string>
        {
            "SemaphoreSlim",
            nameof(ClipboardDecisionScope),
            nameof(ClipboardDecisionItem),
            nameof(ClipboardDecisionPlan),
            nameof(ClipboardDecisionResolutionState),
            "CanonicalValue",
            "RevisionStamp",
            "String",
            "AliasMap",
            "AliasAssignment",
            "ClipboardTextSnapshot",
            "ForegroundTargetSnapshot",
            "ClipboardBypassGrant",
            nameof(IClipboardGenerationSnapshot),
        };

        foreach (var field in fields)
        {
            Assert.DoesNotContain(field.FieldType.Name, forbiddenTypeNames);
        }

        // Gate 031F5C -- the one new dependency THIS gate is allowed to add: the optional Web
        // authorization source, matching the coordinator's own identical widening.
        Assert.Contains(fields, f => f.FieldType == typeof(IWebClipboardAuthorizationSource));

        // PRIVON 0.4.0 -- the one new dependency THIS change is allowed to add: the existing diagnostic seam, nothing wider
        // (no tracker type, no status type, no text-bearing value).
        Assert.Contains(fields, f => f.FieldType == typeof(IClipboardDiagnosticRecorder));
        Assert.DoesNotContain(fields, f => f.FieldType == typeof(ClipboardProtectionStatusTracker));
    }

    [Theory]
    [InlineData(typeof(ClipboardDecisionActionResult))]
    [InlineData(typeof(ClipboardDecisionActionOutcome))]
    public void ActionResultTypes_HaveNoDebuggerAttributes(Type type)
    {
        Assert.Empty(type.GetCustomAttributes(typeof(DebuggerDisplayAttribute), inherit: false));
        Assert.Empty(type.GetCustomAttributes(typeof(DebuggerTypeProxyAttribute), inherit: false));
    }

    // ==================================================================
    // AN. SAME GATE INSTANCE (Coordinator + Resolver)
    // ==================================================================

    // Proves the operation gate a future composition root shares between ClipboardPrivacyCoordinator
    // and ClipboardDecisionActionResolver actually serializes the two, AND that the clipboard
    // notification callback still advances the shared lifecycle immediately even while the resolver
    // holds that same gate (Phase 3B STEP22 audit's CALLBACK_NONBLOCKING_PROOF, extended here to a
    // real cross-consumer scenario).
    [Fact]
    public async Task SameGateInstance_CoordinatorAndResolver_SerializeAndCallbackNeverBlocks()
    {
        var sharedGate = new ClipboardOperationGate();
        var sharedLifecycle = new ClipboardDecisionScopeLifecycle();

        var coordinatorReadTransport = new FakeClipboardReadTransport();
        var coordinatorTargetCapture = new FakeForegroundTargetCapture();
        var coordinatorProcessor = new FakeClipboardPrivacyProcessor();
        var coordinatorWriteTransport = new FakeClipboardWriteTransport();
        var decisionSessionPublisher = new FakeClipboardDecisionSessionPublisher();

        var coordinator = new ClipboardPrivacyCoordinator(
            coordinatorReadTransport, coordinatorTargetCapture, coordinatorProcessor, coordinatorWriteTransport,
            sharedLifecycle, decisionSessionPublisher, sharedGate);

        var resolverTargetCapture = new FakeForegroundTargetCapture();
        var resolverReadTransport = new FakeClipboardReadTransport();
        var resolverWriteTransport = new FakeClipboardWriteTransport();
        var resolverProcessor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider());
        var resolver = new ClipboardDecisionActionResolver(
            sharedGate, sharedLifecycle, resolverTargetCapture, resolverReadTransport, resolverWriteTransport, resolverProcessor);

        coordinator.Start();
        try
        {
            // The coordinator's own worker takes the shared gate for a held-in-flight attempt.
            coordinatorReadTransport.HoldReadsUntilReleased = true;
            coordinatorReadTransport.RaiseChanged(new ClipboardChangeNotification(SequenceNumber: 1, HasReliableSequence: true, HasUnicodeText: true));
            await WaitUntilAsync(() => coordinatorReadTransport.PendingHeldReadCount > 0);

            // Make a scope the ACTIVE scope on the shared lifecycle (via the same TryPublish a real
            // ClipboardDecisionSessionPublisher would use) so the resolver's own IsActive checks
            // actually pass -- otherwise it would return Stale before ever touching the gate/target/
            // read seams this test needs to observe.
            var item = MakeLevel1Item();
            var scope = CreateScope(Level1Text, item);
            Assert.True(sharedLifecycle.TryPublish(sharedLifecycle.CurrentGeneration, scope));
            SetSuccessfulRead(resolverReadTransport, Level1Text);

            // A resolver attempt started now must not be able to proceed past target capture until
            // the coordinator's own attempt releases the shared gate.
            var resolveTask = resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.BypassOnce);

            await Task.Delay(50);
            Assert.Equal(0, resolverTargetCapture.CaptureCallCount); // still blocked on the shared gate

            coordinatorReadTransport.ReleaseNextRead(ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable));

            var firstResult = await resolveTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(resolverTargetCapture.CaptureCallCount >= 1); // proceeded once the gate was released
            Assert.Equal(ClipboardDecisionActionOutcome.Applied, firstResult.Outcome);

            // Publish a SECOND scope active, then start a new resolver attempt held mid-read (so it
            // is holding the shared gate). A brand-new clipboard notification must STILL advance
            // the shared lifecycle immediately, proving the callback never waits on this gate.
            var secondScope = CreateScope(Level1Text, item);
            Assert.True(sharedLifecycle.TryPublish(sharedLifecycle.CurrentGeneration, secondScope));
            resolverReadTransport.HoldReadsUntilReleased = true;
            var secondResolveTask = resolver.ResolveAsync(secondScope, item, ClipboardDecisionIntent.BypassOnce);
            await WaitUntilAsync(() => resolverReadTransport.PendingHeldReadCount > 0);

            var generationBefore = sharedLifecycle.CurrentGeneration;
            coordinatorReadTransport.RaiseChanged(new ClipboardChangeNotification(SequenceNumber: 2, HasReliableSequence: true, HasUnicodeText: false));
            Assert.True(sharedLifecycle.CurrentGeneration > generationBefore); // advanced even though the gate is held elsewhere
            Assert.False(sharedLifecycle.IsActive(secondScope)); // and the held-mid-attempt scope was superseded

            resolverReadTransport.ReleaseNextRead(ClipboardTextReadResult.Success(Snapshot(Level1Text)));
            var secondResult = await secondResolveTask.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(ClipboardDecisionActionOutcome.Stale, secondResult.Outcome); // superseded before it could finish
        }
        finally
        {
            coordinator.Stop();
        }
    }

    // QA follow-up: the same for a decision.
    [Fact]
    public async Task WriteTransportReturnsMutatedButUnverified_KeepsTheOriginalForUndo()
    {
        var lifecycle = new FakeClipboardDecisionScopeLifecycle();
        var readTransport = new FakeClipboardReadTransport();
        var writeTransport = new FakeClipboardWriteTransport();
        var vault = new Privon.Detection.Restoration.SessionVault(
            () => new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), () => "KRTWMB");
        var resolver = new ClipboardDecisionActionResolver(
            new ClipboardOperationGate(), lifecycle, new FakeForegroundTargetCapture(), readTransport, writeTransport,
            new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: vault));
        var item = MakeLevel1Item();
        var scope = CreateScope(Level1Text, item);
        SetSuccessfulRead(readTransport, Level1Text);
        writeTransport.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.NativeFailure, mutated: true) with { EmptiedSequence = 55 };

        await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect);

        Assert.True(vault.TryGetLastProtection(out var original, out _, out var emptied));
        Assert.Equal((Level1Text, 55u), (original, emptied));
    }
}
