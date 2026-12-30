using System.Threading;
using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-23, O-3). The coordinator side of the Controller-approved auto-protect: an outcome that carries a WritePlan AND a DecisionPlan is the processor's "protect everything
// now, keep the decision as the fallback" answer. The write path is the existing one (guarded write, read-back, rollback, the bounded retry). The decision plan is published ONLY when, after the
// existing retries are exhausted without any mutation, the SAME copy is proven to still be there: generation unchanged, still running, the same authorized foreground process, the same clipboard
// sequence and the same text. Anything else publishes nothing and is reported as a rejected write (never as protected). R1, R4-R14. Fakes only, SYNTHETIC data only.
public sealed class O3AutoProtectCoordinatorTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    private const string Raw = "901231-1234567";                  // synthetic, structurally plausible
    private const string Alias = "[주민등록번호1]";

    private static readonly ClipboardChangeNotification TextNotification = new(SequenceNumber: 1, HasReliableSequence: true, HasUnicodeText: true);

    private static ForegroundTargetSnapshot Supported(uint pid = 4242) =>
        new(IsResolved: true, ProcessId: pid, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private static readonly ForegroundTargetSnapshot Unsupported = new(IsResolved: true, ProcessId: 5150, ProcessName: "Notepad");

    private static readonly ClipboardDecisionItem Level3Item = new(new CanonicalValue(PiiType.ResidentRegistrationNumber, "9012311234567"), RiskLevel.Level3);

    private static ClipboardPrivacyProcessingResult NeedsDecisionResult() =>
        new(CandidateCount: 1, TrustedCount: 0, ProtectCount: 0, NeedsDecisionCount: 1, BypassCount: 0);

    private static ClipboardTextReadResult RawRead(uint sequence = 7, string text = Raw) =>
        ClipboardTextReadResult.Success(new ClipboardTextSnapshot(sequence, HasReliableSequence: true, text));

    // The capture is scripted by call number: 1 = the intake, 2-4 = the three retries, 5 = the fallback's own re-validation.
    private sealed class ScriptedCapture : IForegroundTargetCapture
    {
        private int _count;
        public Func<int, ForegroundTargetSnapshot> Policy { get; set; } = _ => Supported();
        public int CaptureCount => Volatile.Read(ref _count);
        public ForegroundTargetSnapshot Capture() => Policy(Interlocked.Increment(ref _count));
    }

    private sealed class Harness : IDisposable
    {
        public required ClipboardPrivacyCoordinator Coordinator { get; init; }
        public required FakeClipboardReadTransport Transport { get; init; }
        public required ScriptedCapture Capture { get; init; }
        public required FakeClipboardPrivacyProcessor Processor { get; init; }
        public required FakeClipboardWriteTransport Write { get; init; }
        public required IClipboardNotificationLifecycle LifecycleView { get; init; }
        public FakeClipboardNotificationLifecycle? Lifecycle { get; init; }
        public required IClipboardDecisionSessionPublisher PublisherView { get; init; }
        public FakeClipboardDecisionSessionPublisher? Publisher { get; init; }
        public required FakeClipboardComposerVerificationHandoff Handoff { get; init; }
        public required FakeClipboardRetryDelay RetryDelay { get; init; }
        public required ClipboardOperationGate Gate { get; init; }
        public required FakeClipboardDiagnosticRecorder Recorder { get; init; }
        public required ClipboardProtectionStatusTracker Tracker { get; init; }

        public void Dispose()
        {
            RetryDelay.BlockUntilReleased = false;
            RetryDelay.ReleaseAll();
            try { Coordinator.Dispose(); } catch { }
            Tracker.Dispose();
        }
    }

    private static Harness CreateStarted(ClipboardDecisionScopeLifecycle? realLifecycle = null, ClipboardDecisionSessionPublisher? realPublisher = null)
    {
        var transport = new FakeClipboardReadTransport { NextReadResult = RawRead() };
        var capture = new ScriptedCapture();
        var processor = new FakeClipboardPrivacyProcessor
        {
            ResultToReturn = NeedsDecisionResult(),
            WritePlanToReturn = new ClipboardWritePlan(Alias),
            DecisionPlanToReturn = new ClipboardDecisionPlan([Level3Item]),
        };
        var write = new FakeClipboardWriteTransport();
        var fakeLifecycle = realLifecycle is null ? new FakeClipboardNotificationLifecycle() : null;
        var fakePublisher = realPublisher is null ? new FakeClipboardDecisionSessionPublisher() : null;
        var handoff = new FakeClipboardComposerVerificationHandoff();
        var retryDelay = new FakeClipboardRetryDelay();
        var recorder = new FakeClipboardDiagnosticRecorder();
        var tracker = new ClipboardProtectionStatusTracker(recorder, Timeout.InfiniteTimeSpan);

        var gate = new ClipboardOperationGate();
        var coordinator = new ClipboardPrivacyCoordinator(
            transport, capture, processor, write,
            (IClipboardNotificationLifecycle?)fakeLifecycle ?? realLifecycle!,
            (IClipboardDecisionSessionPublisher?)fakePublisher ?? realPublisher!,
            gate, handoff, new FakeClipboardComposerVerificationInvalidation(),
            stopTimeoutOverride: null, diagnostics: tracker, retryDelay: retryDelay);
        coordinator.Start();

        return new Harness
        {
            Coordinator = coordinator, Transport = transport, Capture = capture, Processor = processor, Write = write,
            LifecycleView = (IClipboardNotificationLifecycle?)fakeLifecycle ?? realLifecycle!, Lifecycle = fakeLifecycle,
            PublisherView = (IClipboardDecisionSessionPublisher?)fakePublisher ?? realPublisher!, Publisher = fakePublisher,
            Handoff = handoff, RetryDelay = retryDelay, Gate = gate, Recorder = recorder, Tracker = tracker,
        };
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? WaitTimeout);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) return false;
            await Task.Delay(5);
        }

        return true;
    }

    // Proves the first item (and any retry loop / fallback it owns) has completely finished WITHOUT sending another clipboard notification (a newer attempt would own the status):
    // the worker holds the operation gate from the moment it starts an item until the item is done, and it has started once its first capture happened.
    private static async Task<bool> FinishedAsync(Harness h)
    {
        if (!await WaitUntilAsync(() => h.Capture.CaptureCount >= 1)) return false;
        var acquire = h.Gate.WaitAsync();
        if (await Task.WhenAny(acquire, Task.Delay(WaitTimeout)) != acquire) return false;
        h.Gate.Release();
        return true;
    }

    private static IEnumerable<ClipboardDiagnosticTerminalReason> Terminals(Harness h) =>
        h.Recorder.Events.Where(e => e.Stage == ClipboardDiagnosticStage.AttemptTerminal && e.Terminal is not null).Select(e => e.Terminal!.Value);

    // 0.5.0 (docs/restoration.md §10): the bounded budget is 7 attempts (it was 4).
    private const int Attempts = ClipboardPrivacyCoordinator.MaxAttemptsContractDefault;

    private static void ConfigureBusyWrites(Harness h)
    {
        h.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false);
        h.Transport.NextReadResult = RawRead();
    }

    // ------------------------------------------------------------------------------------------------------------------ R1: the write path of the auto-protect outcome (already the existing one)

    [Fact]
    public async Task R1_the_auto_protect_outcome_is_written_once_publishes_no_decision_and_is_verified_only_after_the_write()
    {
        using var h = CreateStarted();
        h.Write.NextResult = ClipboardWriteResult.Success(resultSequence: 9);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Handoff.CallCount >= 1), "the protected write never completed");
        Assert.True(await FinishedAsync(h));

        Assert.Equal(1, h.Write.CallCount);
        Assert.Equal(Alias, Assert.Single(h.Write.ReceivedReplacementTexts));
        Assert.Equal(7u, Assert.Single(h.Write.ReceivedSequences));
        Assert.Equal(0, h.Publisher!.CallCount);                                    // no decision prompt for a protected copy
        Assert.Equal(1, h.Lifecycle!.CompleteEvaluationCallCount);

        var events = h.Recorder.Events.ToList();
        int write = events.FindIndex(e => e.Stage == ClipboardDiagnosticStage.GuardedWriteCompleted);
        int success = events.FindIndex(e => e.Stage == ClipboardDiagnosticStage.AttemptTerminal && e.Terminal == ClipboardDiagnosticTerminalReason.Success);
        Assert.True(write >= 0 && success > write, "Success must be reported only after the guarded write completed");
        Assert.Equal(ProtectionState.Verified, h.Tracker.Current.State);
    }

    // ------------------------------------------------------------------------------------------------------------------ R4: Level 1 without Level 3 keeps the prompt

    [Fact]
    public async Task R4_a_decision_only_outcome_still_publishes_the_decision_and_writes_nothing()
    {
        using var h = CreateStarted();
        h.Processor.WritePlanToReturn = null;

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Publisher!.CallCount >= 1));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Write.CallCount);
        Assert.Equal(ProtectionState.NeedsDecision, h.Tracker.Current.State);
    }

    // ------------------------------------------------------------------------------------------------------------------ R5: a write that keeps failing -> the fallback, only for an unchanged copy

    [Fact]
    public async Task R5_a_write_that_fails_on_every_attempt_falls_back_to_the_decision_prompt_after_the_existing_retries()
    {
        using var h = CreateStarted();
        ConfigureBusyWrites(h);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(
            await WaitUntilAsync(() => h.Publisher!.CallCount >= 1),
            "R5: the write failed on every attempt and the copy was still the same, yet the raw text was left with no decision prompt and no way to protect it");
        Assert.True(await FinishedAsync(h));

        Assert.Equal(Attempts, h.Write.CallCount);                                   // the existing budget: 1 + 6 retries
        Assert.Equal(Attempts - 1, h.RetryDelay.CallCount);
        Assert.Equal(Attempts + 1, h.Transport.ReadCallCount);                       // every attempt + the fallback's own re-validation read
        Assert.Equal(1L, Assert.Single(h.Publisher!.ReceivedExpectedGenerations));
        Assert.Equal(Raw, Assert.Single(h.Publisher.ReceivedRawTexts));
        Assert.Equal(Level3Item, Assert.Single(Assert.Single(h.Publisher.ReceivedDecisionPlans).Items));
        Assert.Equal(ClipboardDiagnosticTerminalReason.DecisionPending, Terminals(h).Last());
        Assert.Equal(Attempts - 1, h.Lifecycle!.AbandonEvaluationCallCount);
        Assert.Equal(1, h.Lifecycle.CompleteEvaluationCallCount);

        var status = h.Tracker.Current;                                              // the failure is not hidden: raw text may remain, nothing claims protection
        Assert.Equal(ProtectionState.NeedsDecision, status.State);
        Assert.False(status.ClaimsProtected);
        Assert.True(status.UnprotectedTextMayRemain);
    }

    private static readonly Func<ClipboardTextReadResult>[] ChangedCopies =
    [
        () => RawRead(sequence: 8),                                                  // a newer clipboard sequence (another copy)
        () => RawRead(sequence: 7, text: "other text"),                              // the same sequence number, different content
        () => ClipboardTextReadResult.Failure(ClipboardReadOutcome.Busy),            // cannot be re-read
        () => ClipboardTextReadResult.Success(new ClipboardTextSnapshot(7, HasReliableSequence: false, Raw)),   // the sequence can no longer be trusted
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task R5_the_fallback_is_never_offered_when_the_copy_is_not_provably_the_same(int variant)
    {
        using var h = CreateStarted();
        h.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false);
        h.Transport.ScriptReadResults([.. Enumerable.Range(0, Attempts).Select(_ => RawRead()), ChangedCopies[variant]()]);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Write.CallCount >= Attempts));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Publisher!.CallCount);                                     // an old decision for content that is no longer the clipboard is never published
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteRejected, Terminals(h).Last());
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
        Assert.False(h.Tracker.Current.ClaimsProtected);
        Assert.True(h.Tracker.Current.UnprotectedTextMayRemain);
    }

    [Fact]
    public async Task R5_the_fallback_is_never_offered_when_the_authorized_target_left()
    {
        using var h = CreateStarted();
        ConfigureBusyWrites(h);
        h.Capture.Policy = n => n <= Attempts ? Supported() : Unsupported;           // the capture after the last attempt is the fallback's re-validation

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Write.CallCount >= Attempts));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteRejected, Terminals(h).Last());
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
    }

    [Fact]
    public async Task R5_the_fallback_is_never_offered_when_another_process_became_the_foreground_target()
    {
        using var h = CreateStarted();
        ConfigureBusyWrites(h);
        h.Capture.Policy = n => n == Attempts + 1 ? Supported(pid: 4343) : Supported();         // still a supported app, but not the one the copy was read for

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Write.CallCount >= Attempts));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
    }

    [Theory]
    [InlineData(ClipboardWriteOutcome.SequenceChanged)]
    [InlineData(ClipboardWriteOutcome.TargetChanged)]
    [InlineData(ClipboardWriteOutcome.Superseded)]
    [InlineData(ClipboardWriteOutcome.ReadBackMismatch)]
    [InlineData(ClipboardWriteOutcome.InvalidText)]
    public async Task R5_R6_R7_a_write_that_failed_for_a_changed_world_is_not_retried_and_never_falls_back(ClipboardWriteOutcome outcome)
    {
        using var h = CreateStarted();
        h.Write.NextResult = ClipboardWriteResult.Failure(outcome, mutated: false);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Write.CallCount >= 1));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(1, h.Write.CallCount);                                          // no second write, no retry
        Assert.Equal(0, h.RetryDelay.CallCount);
        Assert.Equal(1, h.Transport.ReadCallCount);                                  // and no extra read of the raw text
        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteRejected, Terminals(h).Last());
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
        Assert.False(h.Tracker.Current.ClaimsProtected);
    }

    // ------------------------------------------------------------------------------------------------------------------ R10: a rolled-back write

    [Fact]
    public async Task R10_a_native_failure_that_was_rolled_back_stays_a_failure_and_publishes_no_stale_decision()
    {
        using var h = CreateStarted();
        h.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.NativeFailure, mutated: true);    // the original was restored; the clipboard sequence moved on

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Write.CallCount >= Attempts));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.Equal(0, h.Handoff.CallCount);                                        // never handed over as protected
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteRejected, Terminals(h).Last());
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
        Assert.False(h.Tracker.Current.ClaimsProtected);
    }

    // ------------------------------------------------------------------------------------------------------------------ R6: a new copy while the retries wait; R9: Stop while they wait

    [Fact]
    public async Task R6_a_newer_copy_during_the_retry_wait_cancels_the_old_work_and_publishes_nothing_for_it()
    {
        using var h = CreateStarted();
        h.RetryDelay.BlockUntilReleased = true;
        h.Write.ScriptWriteResults(
            ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false),    // generation 1
            ClipboardWriteResult.Success(resultSequence: 9));                            // generation 2

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(h.RetryDelay.WaitUntilEntered(WaitTimeout));

        h.Transport.RaiseChanged(TextNotification);                                      // generation 2 supersedes generation 1
        Assert.True(await WaitUntilAsync(() => h.Lifecycle!.CurrentGeneration >= 2));
        h.RetryDelay.ReleaseNext();

        Assert.True(await WaitUntilAsync(() => h.Handoff.CallCount >= 1));
        Assert.True(await FinishedAsync(h));

        Assert.DoesNotContain(1L, h.Handoff.ReceivedExpectedGenerations);
        Assert.Equal(0, h.Publisher!.CallCount);                                     // nothing for the stale copy, and the new copy needed no fallback
        Assert.Equal(2, h.Write.CallCount);
    }

    [Fact]
    public async Task R9_Stop_during_the_retry_wait_writes_nothing_more_and_publishes_nothing()
    {
        using var h = CreateStarted();
        h.RetryDelay.BlockUntilReleased = true;
        h.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(h.RetryDelay.WaitUntilEntered(WaitTimeout));
        int writesAtStop = h.Write.CallCount;

        var stop = Task.Run(() => h.Coordinator.Stop());
        Assert.True(await WaitUntilAsync(() => h.Transport.StopCallCount >= 1));
        h.RetryDelay.ReleaseNext();
        Assert.True(await WaitUntilAsync(() => stop.IsCompleted));
        await stop;

        Assert.Equal(writesAtStop, h.Write.CallCount);
        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.False(h.Tracker.Current.ClaimsProtected);
    }

    // ------------------------------------------------------------------------------------------------------------------ R13: the session is dropped (screen lock) while the retries wait

    [Fact]
    public async Task R13_a_session_lock_during_the_retry_wait_never_installs_a_decision_scope()
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);
        var published = new List<ClipboardDecisionScope>();
        publisher.ScopePublished += (_, scope) => published.Add(scope);
        using var h = CreateStarted(lifecycle, publisher);
        h.RetryDelay.BlockUntilReleased = true;
        h.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(h.RetryDelay.WaitUntilEntered(WaitTimeout));

        lifecycle.Reset();                                                               // what the session-lock callback does
        h.RetryDelay.ReleaseNext();
        Assert.True(await FinishedAsync(h));

        Assert.False(lifecycle.HasActiveScope);
        Assert.Empty(published);
        Assert.Equal(1, h.Write.CallCount);                                              // the stale retry never wrote
        Assert.False(h.Tracker.Current.ClaimsProtected);
    }

    // ------------------------------------------------------------------------------------------------------------------ R8: an unauthorized target is never read

    [Fact]
    public async Task R8_an_unsupported_target_is_never_read_processed_written_or_published()
    {
        using var h = CreateStarted();
        h.Capture.Policy = _ => Unsupported;

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Capture.CaptureCount >= 1));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Transport.ReadCallCount);
        Assert.Equal(0, h.Processor.CallCount);
        Assert.Equal(0, h.Write.CallCount);
        Assert.Equal(0, h.Publisher!.CallCount);
    }

    // ------------------------------------------------------------------------------------------------------------------ R5 (sequence): an unreliable sequence cannot be re-validated

    [Fact]
    public async Task R5_an_unreliable_sequence_writes_nothing_and_publishes_nothing_but_says_so()
    {
        using var h = CreateStarted();
        h.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(7, HasReliableSequence: false, Raw));

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => Terminals(h).Any()));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(0, h.Write.CallCount);
        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteSkippedUnreliableSequence, Terminals(h).Last());
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
        Assert.True(h.Tracker.Current.UnprotectedTextMayRemain);
    }

    // ------------------------------------------------------------------------------------------------------------------ R12: no personal data in the diagnostics

    [Fact]
    public async Task R12_no_diagnostic_event_or_status_carries_the_raw_text_on_the_fallback_path()
    {
        using var h = CreateStarted();
        ConfigureBusyWrites(h);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Publisher!.CallCount >= 1));
        Assert.True(await FinishedAsync(h));

        foreach (var e in h.Recorder.Events)
        {
            string shown = e.ToString() ?? "";
            Assert.DoesNotContain("901231", shown);
            Assert.DoesNotContain("1234567", shown);
            Assert.DoesNotContain(Alias, shown);
        }

        string status = h.Tracker.Current.ToString();
        Assert.DoesNotContain("901231", status);
    }

    // ------------------------------------------------------------------------------------------------------------------ the fallback's OWN boundary (041-JP-TRIGGER-25)
    //
    // The retry loop already stops for Stop / a newer generation BEFORE it reaches the fallback. These tests hold the fallback's own guarded re-read in flight (the four attempts are scripted, the
    // fifth read is the fallback's) and let the world change DURING it, then hand back the SAME copy (same sequence, same text), so the only thing that can stop the publication is the fallback's
    // own re-check after the read -- remove it and these tests fail.

    private static async Task<Harness> StartWithTheFallbackInsideItsRereadAsync(Harness h)
    {
        h.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false);
        h.Transport.ScriptReadResults([.. Enumerable.Range(0, Attempts).Select(_ => RawRead())]);
        h.Transport.HoldReadsUntilReleased = true;                                   // the read after the last attempt is the fallback's own re-validation
        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Transport.PendingHeldReadCount >= 1), "the fallback never reached its guarded re-read");
        return h;
    }

    [Fact]
    public async Task R9_Stop_during_the_fallbacks_own_guarded_reread_publishes_nothing_even_if_the_same_copy_comes_back()
    {
        using var h = CreateStarted();
        await StartWithTheFallbackInsideItsRereadAsync(h);

        var stop = Task.Run(() => h.Coordinator.Stop());
        Assert.True(await WaitUntilAsync(() => h.Transport.StopCallCount >= 1));
        h.Transport.ReleaseNextRead(RawRead());                                      // the SAME copy: same sequence, same text
        Assert.True(await WaitUntilAsync(() => stop.IsCompleted));
        await stop;

        Assert.Equal(0, h.Publisher!.CallCount);
        Assert.Equal(Attempts, h.Write.CallCount);                                   // and nothing was written after the teardown began
        Assert.False(h.Tracker.Current.ClaimsProtected);
    }

    [Fact]
    public async Task R6_a_generation_succession_during_the_fallbacks_own_reread_publishes_nothing_for_the_old_generation()
    {
        using var h = CreateStarted();
        await StartWithTheFallbackInsideItsRereadAsync(h);

        long advanced = h.Lifecycle!.AdvanceOnClipboardNotification();               // a newer copy arrived: generation 2
        Assert.Equal(2L, advanced);
        h.Transport.HoldReadsUntilReleased = false;
        h.Transport.ReleaseNextRead(RawRead());                                      // the old copy's re-read returns the SAME sequence and text
        Assert.True(await FinishedAsync(h));

        Assert.DoesNotContain(1L, h.Publisher!.ReceivedExpectedGenerations);         // nothing for the superseded generation
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteRejected, Terminals(h).First(t => t != ClipboardDiagnosticTerminalReason.UnauthorizedTarget));
    }

    [Fact]
    public async Task R6_a_new_copy_notification_during_the_fallbacks_own_reread_publishes_nothing_for_the_old_copy()
    {
        using var h = CreateStarted();
        await StartWithTheFallbackInsideItsRereadAsync(h);

        h.Transport.RaiseChanged(TextNotification);                                  // the real notification path: the generation moves synchronously
        Assert.True(await WaitUntilAsync(() => h.Lifecycle!.CurrentGeneration >= 2));
        h.Transport.HoldReadsUntilReleased = false;
        h.Transport.ReleaseNextRead(RawRead());
        Assert.True(await WaitUntilAsync(() => h.Publisher!.CallCount >= 1));        // the NEW copy gets its own fallback after its own retries
        Assert.True(await FinishedAsync(h));

        Assert.DoesNotContain(1L, h.Publisher!.ReceivedExpectedGenerations);
        Assert.Contains(2L, h.Publisher.ReceivedExpectedGenerations);
    }

    [Fact]
    public async Task R13_a_session_lock_during_the_fallbacks_own_reread_installs_no_decision_scope()
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);
        var published = new List<ClipboardDecisionScope>();
        publisher.ScopePublished += (_, scope) => published.Add(scope);
        using var h = CreateStarted(lifecycle, publisher);
        await StartWithTheFallbackInsideItsRereadAsync(h);

        lifecycle.Reset();                                                           // what the session-lock callback does
        h.Transport.HoldReadsUntilReleased = false;
        h.Transport.ReleaseNextRead(RawRead());
        Assert.True(await FinishedAsync(h));

        Assert.False(lifecycle.HasActiveScope);
        Assert.Empty(published);
        Assert.False(h.Tracker.Current.ClaimsProtected);
    }

    // ------------------------------------------------------------------------------------------------------------------ a rejected publication is a rejected write, not a pending decision

    [Fact]
    public async Task R5_when_the_decision_publisher_returns_false_the_attempt_is_a_rejected_write_never_a_pending_decision()
    {
        using var h = CreateStarted();
        h.Publisher!.ResultToReturn = false;                                         // e.g. the generation went stale at the very last moment
        ConfigureBusyWrites(h);

        h.Transport.RaiseChanged(TextNotification);
        Assert.True(await WaitUntilAsync(() => h.Publisher.CallCount >= 1));
        Assert.True(await FinishedAsync(h));

        Assert.Equal(1, h.Publisher.CallCount);                                      // it was attempted
        Assert.DoesNotContain(ClipboardDiagnosticTerminalReason.DecisionPending, Terminals(h));
        Assert.Equal(ClipboardDiagnosticTerminalReason.WriteRejected, Terminals(h).Last());
        Assert.Equal(ProtectionState.Limited, h.Tracker.Current.State);
        Assert.False(h.Tracker.Current.ClaimsProtected);
        Assert.True(h.Tracker.Current.UnprotectedTextMayRemain);
    }

    // ------------------------------------------------------------------------------------------------------------------ R14: nothing else moved

    [Fact]
    public void R14_the_decision_intents_are_still_exactly_Protect_and_BypassOnce_and_the_prompt_gained_nothing()
    {
        Assert.Equal(["BypassOnce", "Protect"], Enum.GetNames<ClipboardDecisionIntent>().OrderBy(n => n, StringComparer.Ordinal).ToArray());

        var surface = typeof(IDecisionPromptSurface).GetMethods().Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            ["CaptureInvocation", "Close", "DisableProtectAction", "Show", "ShowNeutralFailure", "add_Closed", "add_ProtectAllRequested", "remove_Closed", "remove_ProtectAllRequested"],
            surface);
    }

    [Fact]
    public void R14_the_resolver_and_the_session_publisher_keep_their_members_and_the_scope_still_holds_no_text()
    {
        const System.Reflection.BindingFlags own = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;

        var resolver = typeof(ClipboardDecisionActionResolver).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly)
            .Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        // 0.6.0 (Controller, F-3): ProtectWholeCopyAsync, the approval of a decision whose values were not kept.
        Assert.Equal(["EvaluateOneRevisionPassAsync", "ProtectWholeCopyAsync", "ResolveAsync", "ResolveAsync"], resolver);

        var publisher = typeof(ClipboardDecisionSessionPublisher).GetMethods(own).Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["TryPublish", "add_ScopePublished", "remove_ScopePublished"], publisher);

        var scope = typeof(ClipboardDecisionScope);
        Assert.DoesNotContain(scope.GetFields(own), f => f.FieldType == typeof(string));
        Assert.DoesNotContain(scope.GetProperties(own), p => p.PropertyType == typeof(string));
    }

    [Fact]
    public void R14_the_coordinator_gained_no_timer()
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;

        Assert.DoesNotContain(typeof(ClipboardPrivacyCoordinator).GetFields(all), f => f.FieldType == typeof(System.Threading.Timer) || f.FieldType == typeof(System.Timers.Timer));
    }
}
