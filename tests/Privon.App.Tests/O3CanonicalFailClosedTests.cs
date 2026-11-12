using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;
using Privon.Storage;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-25, O-3 security refinement). TRIGGER-24 measured, on both the product baseline and the O-3 code, that a candidate the policy must protect or ask about but that carries
// NO canonical value was silently left out of the decision plan and out of the resolver's overlay: with a second, normal Level 3 value in the same copy the user got a decision prompt, pressed
// Protect All, and the status became Verified while the canonical-less raw value was still in the written text (S2). The required behavior is fail-closed: such a candidate is never silently dropped;
// the attempt ends BEFORE any write as a processing failure (ProtectionState.Error: "the scan could not be completed validly"; the tray says the original text may remain), no decision prompt is
// published, nothing is written and nothing claims protection. A Bypass candidate (category OFF, Level 1 low confidence, trusted) needs no canonical and is never forced into protection.
// S1 = a canonical-less Level 3 alone, S2 = canonical-less Level 3 + a normal Level 3, S3 = a normal Level 3 + a canonical-less Level 2. SYNTHETIC data only.
public sealed class O3CanonicalFailClosedTests
{
    private static readonly ForegroundTargetSnapshot Supported =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private const string Marker3 = "NOCANON3";
    private const string Marker2 = "NOCANON2";
    private const string Marker1 = "NOCANON1";
    private const string Card = "4111-1111-1111-1111";          // a normal Level 3 (global card), canonical present
    private const string Gps = "37.5665,126.9780";              // a normal Level 1 (Medium), canonical present

    private sealed class NullCanonicalDetector(IDetector identity, PiiType type, RiskLevel level, DetectionConfidence confidence, string marker) : IDetector
    {
        public string Name => "NullCanonicalDetector";
        public PiiType PiiType => type;
        public DetectorId Id => identity.Id;
        public int ResolutionRank => identity.ResolutionRank;
        public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

        public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
        {
            string text = context.View.RawText;
            int at = text.IndexOf(marker, StringComparison.Ordinal);
            return at < 0 ? [] : [new DetectionCandidate(type, new RawSpan(at, marker.Length), level, confidence, Canonical: null, Name, DetectorId: Id, ResolutionRank: ResolutionRank)];
        }
    }

    private static IDetector Level3WithoutCanonical() =>
        new NullCanonicalDetector(new ResidentRegistrationNumberDetector(), PiiType.ResidentRegistrationNumber, RiskLevel.Level3, DetectionConfidence.High, Marker3);

    private static IDetector Level2WithoutCanonical() =>
        new NullCanonicalDetector(new EmailDetector(), PiiType.Email, RiskLevel.Level2, DetectionConfidence.High, Marker2);

    private static IDetector Level1MediumWithoutCanonical() =>
        new NullCanonicalDetector(new GpsCoordinateDetector(), PiiType.GpsCoordinate, RiskLevel.Level1, DetectionConfidence.Medium, Marker1);

    private static IDetector Level1LowWithoutCanonical() =>
        new NullCanonicalDetector(new EmailDetector(), PiiType.Email, RiskLevel.Level1, DetectionConfidence.Low, Marker1);

    private static ClipboardPrivacyProcessor Processor(DetectionPipeline pipeline, ProtectionCategorySettings? settings = null) =>
        new(pipeline, new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(settings ?? ProtectionCategorySettings.AllOn));

    private static ClipboardTextSnapshot Snapshot(string text) => new(7, HasReliableSequence: true, text);

    private sealed record Observed(
        ClipboardProtectionStatus Status, int Writes, IReadOnlyList<string> WrittenTexts, bool HasDecisionScope,
        ClipboardDecisionActionOutcome? AfterProtectAll, ClipboardProtectionStatus StatusAfterProtectAll);

    // The real chain: coordinator -> real processor -> real publisher/lifecycle -> (when a decision scope exists) the real resolver. Only the clipboard transports are fakes.
    private static async Task<Observed> RunAsync(DetectionPipeline pipeline, string text, ProtectionCategorySettings? settings = null)
    {
        var read = new FakeClipboardReadTransport { NextReadResult = ClipboardTextReadResult.Success(Snapshot(text)) };
        var target = new FakeForegroundTargetCapture { SnapshotToReturn = Supported };
        var write = new FakeClipboardWriteTransport { NextResult = ClipboardWriteResult.Success(resultSequence: 9) };
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var tracker = new ClipboardProtectionStatusTracker(scanWatchdog: Timeout.InfiniteTimeSpan);
        var gate = new ClipboardOperationGate();
        var processor = Processor(pipeline, settings);
        var handoff = new FakeClipboardComposerVerificationHandoff();
        var coordinator = new ClipboardPrivacyCoordinator(
            read, target, processor, write, lifecycle, new ClipboardDecisionSessionPublisher(lifecycle), gate, handoff,
            new FakeClipboardComposerVerificationInvalidation(), stopTimeoutOverride: null, diagnostics: tracker, retryDelay: new FakeClipboardRetryDelay());
        coordinator.Start();
        try
        {
            read.RaiseChanged(new ClipboardChangeNotification(7, true, true));
            for (int i = 0; i < 300 && tracker.Current.CompletedAttempts == 0; i++) await Task.Delay(10);
            await Task.Delay(250);

            var afterCopy = tracker.Current;
            int writesAfterCopy = write.CallCount;
            bool hasScope = lifecycle.HasActiveScope;
            ClipboardDecisionActionOutcome? outcome = null;
            var afterProtectAll = afterCopy;

            if (lifecycle.GetActiveScope() is { } scope)
            {
                var resolver = new ClipboardDecisionActionResolver(gate, lifecycle, target, read, write, processor, handoff, diagnostics: tracker);
                foreach (var item in scope.Items)
                    outcome = (await resolver.ResolveAsync(scope, item, ClipboardDecisionIntent.Protect)).Outcome;
                afterProtectAll = tracker.Current;
            }

            return new Observed(afterCopy, writesAfterCopy, write.ReceivedReplacementTexts.ToArray(), hasScope, outcome, afterProtectAll);
        }
        finally
        {
            coordinator.Dispose();
            tracker.Dispose();
        }
    }

    // The invariant behind S2: a write whose text still carries the canonical-less raw value may never be followed by Verified.
    private static void AssertNoVerifiedWithResidue(Observed o, string marker)
    {
        bool residue = o.WrittenTexts.Any(t => t.Contains(marker, StringComparison.Ordinal));
        if (residue)
        {
            Assert.False(o.StatusAfterProtectAll.ClaimsProtected, "the status claims protection while a value the policy must protect is still in the written text");
            Assert.NotEqual(ProtectionState.Verified, o.StatusAfterProtectAll.State);
        }
    }

    private static void AssertFailedClosed(Observed o)
    {
        Assert.Equal(ProtectionState.Error, o.Status.State);                         // the scan could not be completed validly
        Assert.False(o.Status.ClaimsProtected);
        Assert.True(o.Status.UnprotectedTextMayRemain);                               // the tray says the original text may remain
        Assert.Equal(0, o.Writes);                                                    // nothing was written, nothing was deleted
        Assert.False(o.HasDecisionScope);                                             // and no decision prompt that could only end in a false Verified
        Assert.Null(o.AfterProtectAll);
    }

    // ------------------------------------------------------------------------------------------------------------------ S1 / S2 / S3 through the real chain

    [Fact]
    public async Task S1_a_Level3_candidate_without_canonical_alone_fails_closed()
    {
        var o = await RunAsync(new DetectionPipeline([Level3WithoutCanonical()]), Marker3);

        AssertFailedClosed(o);
    }

    [Fact]
    public async Task S2_a_Level3_without_canonical_beside_a_normal_Level3_fails_closed_before_any_write_and_is_never_Verified()
    {
        var o = await RunAsync(new DetectionPipeline([Level3WithoutCanonical(), new CardNumberDetector()]), $"{Marker3} {Card}");

        AssertNoVerifiedWithResidue(o, Marker3);                                      // the invariant first: this is what failed before the fix
        AssertFailedClosed(o);
    }

    [Fact]
    public async Task S2_the_same_hole_for_a_Level1_candidate_without_canonical_beside_a_normal_Level1()
    {
        var o = await RunAsync(new DetectionPipeline([Level1MediumWithoutCanonical(), new GpsCoordinateDetector()]), $"{Marker1} {Gps}");

        AssertNoVerifiedWithResidue(o, Marker1);
        AssertFailedClosed(o);
    }

    [Fact]
    public async Task S3_a_normal_Level3_beside_a_Level2_without_canonical_fails_closed_before_any_write()
    {
        var o = await RunAsync(new DetectionPipeline([Level2WithoutCanonical(), new ResidentRegistrationNumberDetector()]), $"{Marker2} 901231-1234567");

        AssertFailedClosed(o);
    }

    // ------------------------------------------------------------------------------------------------------------------ the processor itself fails before building any plan (Process and ProcessWithAutoProtect)

    public static TheoryData<int> Scenarios => new() { 0, 1, 2, 3 };

    private static (DetectionPipeline Pipeline, string Text) Scenario(int index) => index switch
    {
        0 => (new DetectionPipeline([Level3WithoutCanonical()]), Marker3),
        1 => (new DetectionPipeline([Level3WithoutCanonical(), new CardNumberDetector()]), $"{Marker3} {Card}"),
        2 => (new DetectionPipeline([Level2WithoutCanonical(), new ResidentRegistrationNumberDetector()]), $"{Marker2} 901231-1234567"),
        _ => (new DetectionPipeline([Level1MediumWithoutCanonical(), new GpsCoordinateDetector()]), $"{Marker1} {Gps}"),
    };

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void The_processor_throws_before_any_plan_exists_for_both_entry_points(int index)
    {
        var (pipeline, text) = Scenario(index);
        IClipboardPrivacyProcessor processor = Processor(pipeline);

        Assert.Throws<InvalidOperationException>(() => processor.Process(Supported, Snapshot(text)));
        Assert.Throws<InvalidOperationException>(() => processor.ProcessWithAutoProtect(Supported, Snapshot(text)));
    }

    [Theory]
    [MemberData(nameof(Scenarios))]
    public void The_failure_message_carries_no_value_and_no_marker(int index)
    {
        var (pipeline, text) = Scenario(index);

        var ex = Assert.ThrowsAny<Exception>(() => ((IClipboardPrivacyProcessor)Processor(pipeline)).ProcessWithAutoProtect(Supported, Snapshot(text)));

        Assert.DoesNotContain("NOCANON", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("4111", ex.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("901231", ex.Message, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------------------------------------------------------ controls: a normal Bypass / OFF / excluded value is never forced into protection

    [Fact]
    public async Task Control_a_candidate_without_canonical_that_the_category_switch_bypasses_does_not_fail_and_is_left_alone()
    {
        var settings = ProtectionCategorySettings.AllOn with { EmailEnabled = false };

        var o = await RunAsync(new DetectionPipeline([Level2WithoutCanonical(), new CardNumberDetector()]), $"{Marker2} {Card}", settings);

        Assert.Equal(ProtectionState.Verified, o.Status.State);                      // the normal Level 3 is protected at once
        Assert.Equal(1, o.Writes);
        string written = Assert.Single(o.WrittenTexts);
        Assert.DoesNotContain("4111", written, StringComparison.Ordinal);
        Assert.Contains(Marker2, written, StringComparison.Ordinal);                  // the OFF category is not forced into protection
        Assert.False(o.HasDecisionScope);
    }

    [Fact]
    public async Task Control_a_low_confidence_Level1_without_canonical_is_a_Bypass_and_does_not_fail()
    {
        var o = await RunAsync(new DetectionPipeline([Level1LowWithoutCanonical(), new CardNumberDetector()]), $"{Marker1} {Card}");

        Assert.Equal(ProtectionState.Verified, o.Status.State);
        Assert.Equal(1, o.Writes);
        Assert.Contains(Marker1, Assert.Single(o.WrittenTexts), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Control_normal_candidates_are_unchanged_a_Level3_is_protected_at_once_and_a_Level1_alone_still_asks()
    {
        var card = await RunAsync(new DetectionPipeline([new CardNumberDetector()]), Card);
        Assert.Equal(ProtectionState.Verified, card.Status.State);
        Assert.Equal(1, card.Writes);

        var gps = await RunAsync(new DetectionPipeline([new GpsCoordinateDetector()]), Gps);
        Assert.Equal(ProtectionState.NeedsDecision, gps.Status.State);              // Level 1 alone keeps the decision prompt
        Assert.Equal(0, gps.Writes);
        Assert.True(gps.HasDecisionScope);
    }

    [Fact]
    public void Control_no_candidates_and_only_bypassed_candidates_still_produce_no_plan_and_no_failure()
    {
        var none = ((IClipboardPrivacyProcessor)Processor(new DetectionPipeline([new CardNumberDetector()]))).ProcessWithAutoProtect(Supported, Snapshot("오늘 날씨가 좋네요"));
        Assert.Null(none.WritePlan);
        Assert.Null(none.DecisionPlan);

        var bypassOnly = ((IClipboardPrivacyProcessor)Processor(new DetectionPipeline([Level1LowWithoutCanonical()]))).ProcessWithAutoProtect(Supported, Snapshot(Marker1));
        Assert.Null(bypassOnly.WritePlan);
        Assert.Null(bypassOnly.DecisionPlan);
    }
}
