using System.Reflection;
using System.Text.RegularExpressions;
using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// 041-JP-TRIGGER-03 (non-release diagnostic). The intake observations of ClipboardPrivacyCoordinator: they must tell apart "the foreground signal never
// arrived", "it arrived and was replaced in the mailbox", "the target was rejected (and why)", "the capture failed (and at which step)", "the claim was
// refused (and why)" and "an exception ended it" -- and with diagnostics OFF the coordinator must behave exactly as before. All doubles are OS-free;
// all text is synthetic.
public class ForegroundIntakeDiagnosticTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);
    private static readonly ClipboardChangeNotification TextNotification = new(SequenceNumber: 1, HasReliableSequence: true, HasUnicodeText: true);
    private static readonly ForegroundTargetSnapshot ChatGpt = new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
        PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");
    private static readonly ForegroundTargetSnapshot Notepad = new(IsResolved: true, ProcessId: 77, ProcessName: "notepad");

    // A foreground trigger that also exposes the signal id (what ClipboardForegroundTrigger does over the real monitor).
    private sealed class SignalTrigger : IClipboardForegroundTrigger, IForegroundSignalIdSource
    {
        public event EventHandler? Changed;
        public long CurrentSignalId { get; private set; }
        public void Start() { }
        public void Stop() { }

        public void Raise(long signalId = 0)
        {
            CurrentSignalId = signalId;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    // A capture that offers the optional step overload; counts BOTH entry points so a test can prove there is exactly one capture per attempt.
    private sealed class StepCapture : IForegroundTargetCapture, IForegroundTargetCaptureWithStep
    {
        private int _plainCalls;
        private int _stepCalls;
        public ForegroundTargetSnapshot Snapshot { get; set; } = ChatGpt;
        public ForegroundCaptureFailureStep Step { get; set; } = ForegroundCaptureFailureStep.None;
        public int ThrowOnCall { get; set; }
        public int PlainCalls => Volatile.Read(ref _plainCalls);
        public int StepCalls => Volatile.Read(ref _stepCalls);
        public int TotalCalls => PlainCalls + StepCalls;

        public ForegroundTargetSnapshot Capture()
        {
            int n = Interlocked.Increment(ref _plainCalls) + StepCalls;
            if (ThrowOnCall == n) throw new InvalidOperationException("synthetic capture failure");
            return Snapshot;
        }

        public ForegroundTargetSnapshot Capture(out ForegroundCaptureFailureStep failureStep)
        {
            int n = Interlocked.Increment(ref _stepCalls) + PlainCalls;
            if (ThrowOnCall == n) throw new InvalidOperationException("synthetic capture failure");
            failureStep = Step;
            return Snapshot;
        }
    }

    private sealed class Rig
    {
        public required ClipboardPrivacyCoordinator Coordinator { get; init; }
        public required FakeClipboardReadTransport Transport { get; init; }
        public required StepCapture Capture { get; init; }
        public required FakeClipboardPrivacyProcessor Processor { get; init; }
        public required FakeClipboardWriteTransport Writes { get; init; }
        public required ClipboardDecisionScopeLifecycle Lifecycle { get; init; }
        public required SignalTrigger Trigger { get; init; }
        public required ClipboardOperationGate Gate { get; init; }
        public required FakeClipboardDiagnosticRecorder Diagnostics { get; init; }
        public required FakeClipboardRetryDelay RetryDelay { get; init; }

        public IReadOnlyList<ClipboardDiagnosticEvent> Events => Diagnostics.Events;

        public IReadOnlyList<ClipboardDiagnosticEvent> Of(ClipboardDiagnosticStage stage) => Events.Where(e => e.Stage == stage).ToArray();
    }

    private static Rig CreateRig(bool intakeDiagnostics, IClipboardDiagnosticRecorder? recorder = null)
    {
        var transport = new FakeClipboardReadTransport
        {
            NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(5, true, "synthetic clipboard text")),
        };
        var capture = new StepCapture();
        var processor = new FakeClipboardPrivacyProcessor();
        var writes = new FakeClipboardWriteTransport();
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);
        var gate = new ClipboardOperationGate();
        var trigger = new SignalTrigger();
        var diagnostics = new FakeClipboardDiagnosticRecorder();
        var retry = new FakeClipboardRetryDelay();

        var coordinator = new ClipboardPrivacyCoordinator(
            transport, capture, processor, writes, lifecycle, publisher, gate,
            new FakeClipboardComposerVerificationHandoff(), new FakeClipboardComposerVerificationInvalidation(),
            diagnostics: recorder ?? diagnostics, foregroundTrigger: trigger, retryDelay: retry, intakeDiagnostics: intakeDiagnostics);
        coordinator.Start();

        return new Rig
        {
            Coordinator = coordinator, Transport = transport, Capture = capture, Processor = processor, Writes = writes, Lifecycle = lifecycle,
            Trigger = trigger, Gate = gate, Diagnostics = diagnostics, RetryDelay = retry,
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition was not met within the timeout.");
            await Task.Delay(10);
        }
    }

    private static bool Has(Rig rig, ClipboardDiagnosticStage stage, int count = 1) => rig.Of(stage).Count >= count;

    private static readonly ClipboardDiagnosticStage[] IntakeStages =
    [
        ClipboardDiagnosticStage.ForegroundSignalReceived, ClipboardDiagnosticStage.IntakeEnqueued, ClipboardDiagnosticStage.IntakeDequeued,
        ClipboardDiagnosticStage.IntakeCaptured, ClipboardDiagnosticStage.ClaimAttempted, ClipboardDiagnosticStage.IntakeTerminal,
    ];

    private static IReadOnlyList<ClipboardDiagnosticEvent> IntakeEvents(Rig rig) => rig.Events.Where(e => IntakeStages.Contains(e.Stage)).ToArray();

    // ============================================================ the whole F path, in order, correlated

    [Fact]
    public async Task ForegroundSignal_ThatIsAuthorizedAndClaimed_ShowsEveryIntakeStageInOrder_WithOneItemId_AndTheSignalId()
    {
        var rig = CreateRig(intakeDiagnostics: true);

        rig.Trigger.Raise(signalId: 41);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.AttemptTerminal));
        rig.Coordinator.Stop();

        var intake = IntakeEvents(rig);
        Assert.Equal(
            [
                ClipboardDiagnosticStage.ForegroundSignalReceived, ClipboardDiagnosticStage.IntakeEnqueued, ClipboardDiagnosticStage.IntakeDequeued,
                ClipboardDiagnosticStage.IntakeCaptured, ClipboardDiagnosticStage.ClaimAttempted,
            ],
            intake.Select(e => e.Stage).ToArray());

        var itemId = intake[0].ItemId;
        Assert.NotNull(itemId);
        Assert.All(intake, e =>
        {
            Assert.Equal(itemId, e.ItemId);
            Assert.Equal(41L, e.SignalId);
            Assert.Equal(ClipboardCoordinatorTriggerKind.ForegroundChanged, e.Trigger);
        });

        Assert.Equal(0, intake[1].PendingBeforeWrite);
        Assert.True(intake[1].MailboxAccepted);

        var captured = intake[3];
        Assert.True(captured.TargetResolved);
        Assert.True(captured.TargetAuthorized);
        Assert.Equal(ClipboardAuthorizationKind.WindowsTarget, captured.AuthorizationKind);
        Assert.Equal(TargetGateRejection.None, captured.GateRejection);
        Assert.Equal(PackageIdentityResolution.Resolved, captured.PackageIdentity);
        Assert.Equal(ForegroundCaptureFailureStep.None, captured.CaptureFailure);
        Assert.Equal("ChatGPT", captured.TargetProcessName);

        var claim = intake[4];
        Assert.True(claim.ClaimSucceeded);
        Assert.Equal(ClaimFailureKind.None, claim.ClaimFailure);

        // the existing pipeline stages follow for the generation that was claimed
        Assert.Contains(rig.Events, e => e.Stage == ClipboardDiagnosticStage.GuardedReadCompleted && e.AttemptId == claim.AttemptId);

        // causal order, by monotonic time (the list order is the order of Record() calls, which two threads may interleave)
        for (int i = 1; i < intake.Count; i++)
            Assert.True(intake[i].MonotonicTicks >= intake[i - 1].MonotonicTicks, $"{intake[i].Stage} must not be earlier than {intake[i - 1].Stage}");
    }

    [Fact]
    public async Task ClipboardChange_ShowsItsOwnItemId_AndTheSameStagesWithoutASignalId()
    {
        var rig = CreateRig(intakeDiagnostics: true);

        rig.Transport.RaiseChanged(TextNotification);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.AttemptTerminal));
        rig.Coordinator.Stop();

        var intake = IntakeEvents(rig);
        Assert.Equal(
            [ClipboardDiagnosticStage.IntakeEnqueued, ClipboardDiagnosticStage.IntakeDequeued, ClipboardDiagnosticStage.IntakeCaptured, ClipboardDiagnosticStage.ClaimAttempted],
            intake.Select(e => e.Stage).ToArray());
        Assert.All(intake, e =>
        {
            Assert.Equal(ClipboardCoordinatorTriggerKind.ClipboardChanged, e.Trigger);
            Assert.Null(e.SignalId);
            Assert.Equal(1L, e.AttemptId);               // the clipboard generation
            Assert.Equal(intake[0].ItemId, e.ItemId);
        });
    }

    // ============================================================ target rejected: which condition

    [Fact]
    public async Task ForegroundSignal_OnAnUnsupportedProcess_IsRejectedWithItsReason_AndNeverClaimsOrReads()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        rig.Capture.Snapshot = Notepad;

        rig.Trigger.Raise(signalId: 3);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeTerminal));
        rig.Coordinator.Stop();

        var captured = Assert.Single(rig.Of(ClipboardDiagnosticStage.IntakeCaptured));
        Assert.False(captured.TargetAuthorized);
        Assert.Equal(ClipboardAuthorizationKind.Outside, captured.AuthorizationKind);
        Assert.Equal(TargetGateRejection.ProcessNameNotSupported, captured.GateRejection);
        Assert.Equal("notepad", captured.TargetProcessName);

        var end = Assert.Single(rig.Of(ClipboardDiagnosticStage.IntakeTerminal));
        Assert.Equal(IntakeEndReason.UnauthorizedTarget, end.IntakeEnd);
        Assert.Equal(ClipboardCoordinatorTriggerKind.ForegroundChanged, end.Trigger);
        Assert.Empty(rig.Of(ClipboardDiagnosticStage.ClaimAttempted));
        Assert.DoesNotContain(nameof(FakeClipboardReadTransport.ReadTextSnapshotAsync), rig.Transport.CallLog);
    }

    public static IEnumerable<object[]> GateReasons()
    {
        yield return [new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 1, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "Other.Family_abc"), (int)TargetGateRejection.PackageFamilyNotSupported];
        yield return [new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 1, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.NoPackage), (int)TargetGateRejection.PackageIdentityNotResolved];
        yield return [new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 1, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Unresolved), (int)TargetGateRejection.PackageIdentityNotResolved];
        yield return [new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 1, ProcessName: "claude", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "Claude_x"), (int)TargetGateRejection.ClaudeRequirementsNotMet];
        yield return [new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 1, ProcessName: "explorer"), (int)TargetGateRejection.ProcessNameNotSupported];
        yield return [default(ForegroundTargetSnapshot), (int)TargetGateRejection.Unresolved];
    }

    [Theory]
    [MemberData(nameof(GateReasons))]
    public void TargetGateDiagnosis_NamesTheFailedCondition_AndNeverContradictsTheGate(ForegroundTargetSnapshot snapshot, int expected)
    {
        Assert.Equal((TargetGateRejection)expected, TargetGateDiagnosis.Describe(snapshot));
        Assert.Null(TargetGate.Match(snapshot));
    }

    [Fact]
    public void TargetGateDiagnosis_SaysNone_ExactlyWhenTheGateAccepts()
    {
        Assert.Equal(TargetGateRejection.None, TargetGateDiagnosis.Describe(ChatGpt));
        Assert.NotNull(TargetGate.Match(ChatGpt));
    }

    // ============================================================ capture failure: which step

    [Fact]
    public async Task ForegroundSignal_WhoseCaptureFails_ShowsTheFailingStep_AndUsesExactlyOneCapture()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        rig.Capture.Snapshot = default;
        rig.Capture.Step = ForegroundCaptureFailureStep.NoForegroundWindow;

        rig.Trigger.Raise(signalId: 9);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeTerminal));
        rig.Coordinator.Stop();

        var captured = Assert.Single(rig.Of(ClipboardDiagnosticStage.IntakeCaptured));
        Assert.False(captured.TargetResolved);
        Assert.Equal(ForegroundCaptureFailureStep.NoForegroundWindow, captured.CaptureFailure);
        Assert.Equal(TargetGateRejection.Unresolved, captured.GateRejection);
        Assert.Null(captured.TargetProcessName);
        Assert.Equal(IntakeEndReason.UnauthorizedTarget, Assert.Single(rig.Of(ClipboardDiagnosticStage.IntakeTerminal)).IntakeEnd);

        Assert.Equal(1, rig.Capture.TotalCalls);          // one capture per attempt, through the step overload only
        Assert.Equal(1, rig.Capture.StepCalls);
        Assert.Equal(0, rig.Capture.PlainCalls);
    }

    // ============================================================ claim refused: which reason

    [Fact]
    public async Task SecondForegroundSignal_ForAnAlreadyEvaluatedGeneration_IsRefusedAsEvaluated()
    {
        var rig = CreateRig(intakeDiagnostics: true);

        rig.Trigger.Raise(signalId: 1);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.AttemptTerminal));
        rig.Trigger.Raise(signalId: 2);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeTerminal));
        rig.Coordinator.Stop();

        var claims = rig.Of(ClipboardDiagnosticStage.ClaimAttempted);
        Assert.Equal(2, claims.Count);
        Assert.True(claims[0].ClaimSucceeded);
        Assert.False(claims[1].ClaimSucceeded);
        Assert.Equal(ClaimFailureKind.EvaluationEvaluated, claims[1].ClaimFailure);
        Assert.Equal(ClipboardEvaluationState.Evaluated, claims[1].EvaluationStateObserved);
        Assert.Equal(claims[1].AttemptId, claims[1].CurrentGenerationAfter);
        Assert.Equal(IntakeEndReason.ClaimRejected, Assert.Single(rig.Of(ClipboardDiagnosticStage.IntakeTerminal)).IntakeEnd);
        Assert.Equal(1, rig.Processor.CallCount);
    }

    [Fact]
    public async Task SecondForegroundSignal_QueuedBehindARunningAttempt_IsOnlyClaimedAfterItEnds_AndThenRefusedAsEvaluated()
    {
        // The worker is a single serial lane that holds the operation gate for a whole attempt: a second item cannot reach its claim while the first
        // is still reading, so "in progress" is never what a queued second signal sees -- it sees the finished (Terminal) first attempt.
        var rig = CreateRig(intakeDiagnostics: true);
        rig.Transport.HoldReadsUntilReleased = true;

        rig.Trigger.Raise(signalId: 1);
        await WaitUntilAsync(() => rig.Transport.PendingHeldReadCount == 1);
        rig.Trigger.Raise(signalId: 2);
        await WaitUntilAsync(() => rig.Of(ClipboardDiagnosticStage.IntakeEnqueued).Count == 2);
        await Task.Delay(100);
        Assert.Single(rig.Of(ClipboardDiagnosticStage.ClaimAttempted));            // only the first claim so far: the second item is still waiting its turn

        rig.Transport.ReleaseNextRead(ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable));      // Terminal -> Evaluated
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeTerminal));
        rig.Coordinator.Stop();

        var refused = rig.Of(ClipboardDiagnosticStage.ClaimAttempted).Single(e => e.ClaimSucceeded == false);
        Assert.Equal(ClaimFailureKind.EvaluationEvaluated, refused.ClaimFailure);
        Assert.Equal(2L, rig.Of(ClipboardDiagnosticStage.IntakeTerminal).Single().SignalId);
    }

    [Fact]
    public async Task ClaimHeldByAnotherClaimant_IsRefusedAsInProgress()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        Assert.True(rig.Lifecycle.TryBeginEvaluation(0));                         // somebody else holds the claim of the current generation

        rig.Trigger.Raise(signalId: 1);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeTerminal));
        rig.Coordinator.Stop();

        var refused = Assert.Single(rig.Of(ClipboardDiagnosticStage.ClaimAttempted));
        Assert.Equal(ClaimFailureKind.EvaluationInProgress, refused.ClaimFailure);
        Assert.Equal(ClipboardEvaluationState.InProgress, refused.EvaluationStateObserved);
        Assert.Equal(0, rig.Processor.CallCount);
    }

    [Fact]
    public async Task ClipboardItem_WhoseGenerationWasAdvancedBeforeItsClaim_IsRefusedAsStale()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        await rig.Gate.WaitAsync();                                   // hold the operation gate: the worker dequeues item 1 and waits for it
        bool released = false;
        try
        {
            rig.Transport.RaiseChanged(TextNotification);             // generation 1, item 1
            await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeDequeued));
            rig.Transport.RaiseChanged(TextNotification);             // generation 2, item 2 waits in the mailbox
            await WaitUntilAsync(() => rig.Of(ClipboardDiagnosticStage.IntakeEnqueued).Count == 2);
            rig.Gate.Release();
            released = true;

            await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.AttemptTerminal));
            rig.Coordinator.Stop();
        }
        finally
        {
            if (!released) rig.Gate.Release();
        }

        var stale = rig.Of(ClipboardDiagnosticStage.ClaimAttempted).Single(e => e.ClaimSucceeded == false);
        Assert.Equal(1L, stale.AttemptId);
        Assert.Equal(ClaimFailureKind.GenerationStale, stale.ClaimFailure);
        Assert.Equal(2L, stale.CurrentGenerationAfter);
        Assert.Contains(rig.Of(ClipboardDiagnosticStage.ClaimAttempted), e => e.AttemptId == 2 && e.ClaimSucceeded == true);
    }

    // ============================================================ mailbox replacement is visible

    [Fact]
    public async Task ForegroundSignal_ThatReplacesAPendingItem_ShowsPendingBeforeWriteOne_AndTheReplacedItemIsNeverDequeued()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        await rig.Gate.WaitAsync();
        try
        {
            rig.Trigger.Raise(signalId: 1);                                           // item A: dequeued, the worker waits for the gate
            await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeDequeued));
            rig.Trigger.Raise(signalId: 2);                                           // item B: pending
            rig.Trigger.Raise(signalId: 3);                                           // item C: replaces B (DropOldest)
            await WaitUntilAsync(() => rig.Of(ClipboardDiagnosticStage.IntakeEnqueued).Count == 3);
        }
        finally
        {
            rig.Gate.Release();
        }

        await WaitUntilAsync(() => rig.Of(ClipboardDiagnosticStage.IntakeDequeued).Count == 2);
        rig.Coordinator.Stop();

        var enqueued = rig.Of(ClipboardDiagnosticStage.IntakeEnqueued);
        Assert.Equal([0, 0, 1], enqueued.Select(e => e.PendingBeforeWrite).ToArray());
        var itemB = enqueued[1].ItemId;
        var dequeuedItems = rig.Of(ClipboardDiagnosticStage.IntakeDequeued).Select(e => e.ItemId).ToArray();
        Assert.DoesNotContain(itemB, dequeuedItems);
        Assert.Contains(enqueued[2].ItemId, dequeuedItems);
    }

    // ============================================================ an exception in the intake

    [Fact]
    public async Task ExceptionInTheIntake_IsReportedByTypeOnly_AndTheNextSignalIsStillProcessed()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        rig.Capture.ThrowOnCall = 1;

        rig.Trigger.Raise(signalId: 1);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.IntakeTerminal));

        var failed = Assert.Single(rig.Of(ClipboardDiagnosticStage.IntakeTerminal));
        Assert.Equal(IntakeEndReason.IntakeException, failed.IntakeEnd);
        Assert.Equal("InvalidOperationException", failed.ExceptionTypeName);
        Assert.Equal(ClipboardCoordinatorTriggerKind.ForegroundChanged, failed.Trigger);

        rig.Trigger.Raise(signalId: 2);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.AttemptTerminal));
        rig.Coordinator.Stop();
        Assert.Contains(rig.Of(ClipboardDiagnosticStage.ClaimAttempted), e => e.ClaimSucceeded == true);
        Assert.DoesNotContain("synthetic capture failure", string.Join('\n', rig.Events.Select(e => e.ToString())));
    }

    // ============================================================ a bounded retry that stops

    [Fact]
    public async Task AutonomousRetry_ThatFindsANewerGeneration_ReportsRetryStoppedGenerationMoved()
    {
        var rig = CreateRig(intakeDiagnostics: true);
        rig.RetryDelay.BlockUntilReleased = true;
        rig.Transport.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.Busy);

        rig.Transport.RaiseChanged(TextNotification);                                  // generation 1: Busy -> the retry waits in its delay
        await WaitUntilAsync(() => rig.RetryDelay.PendingCount == 1);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(6, true, "synthetic clipboard text"));
        rig.Transport.RaiseChanged(TextNotification);                                  // generation 2 supersedes it
        rig.RetryDelay.ReleaseNext();

        await WaitUntilAsync(() => rig.Of(ClipboardDiagnosticStage.IntakeTerminal).Any(e => e.IntakeEnd == IntakeEndReason.RetryStoppedGenerationMoved));
        rig.RetryDelay.ReleaseAll();
        rig.Coordinator.Stop();

        var stopped = rig.Of(ClipboardDiagnosticStage.IntakeTerminal).Single(e => e.IntakeEnd == IntakeEndReason.RetryStoppedGenerationMoved);
        Assert.Equal(1L, stopped.AttemptId);
    }

    // ============================================================ diagnostics OFF: nothing new, nothing different

    [Fact]
    public async Task WithIntakeDiagnosticsOff_NoIntakeStageIsRecorded_AndNoItemIdIsAssigned()
    {
        var rig = CreateRig(intakeDiagnostics: false);

        rig.Transport.RaiseChanged(TextNotification);
        await WaitUntilAsync(() => Has(rig, ClipboardDiagnosticStage.AttemptTerminal));
        rig.Trigger.Raise(signalId: 5);
        await Task.Delay(100);
        rig.Coordinator.Stop();

        Assert.Empty(IntakeEvents(rig));
        Assert.All(rig.Events, e =>
        {
            Assert.Null(e.ItemId);
            Assert.Null(e.SignalId);
            Assert.Null(e.Trigger);
            Assert.Null(e.GateRejection);
        });
        Assert.Equal(0, rig.Capture.StepCalls);                                         // the plain Capture() is the only entry point used
        Assert.Equal(2, rig.Capture.PlainCalls);
    }

    private static string Project(ClipboardDiagnosticEvent e) =>
        $"{e.Stage}|{e.AttemptId}|{e.Terminal}|{e.TargetAuthorized}|{e.TargetProcessName}|{e.ReadOutcome}|{e.WriteOutcome}|{e.CandidateCount}|{e.ProtectCount}|{e.HasWritePlan}|{e.MailboxAccepted}|{e.RewriteVerified}";

    private sealed record Observed(string[] Reads, string[] Writes, int ProcessorCalls, long Generation, int CaptureCalls, string[] LegacyEvents);

    private static async Task<Observed> RunScriptAsync(bool intakeDiagnostics)
    {
        var rig = CreateRig(intakeDiagnostics);
        int Terminals() => rig.Of(ClipboardDiagnosticStage.AttemptTerminal).Count;

        // 1. a copy while an unsupported app is in front: nothing may be scanned
        rig.Capture.Snapshot = Notepad;
        rig.Transport.RaiseChanged(TextNotification);
        await WaitUntilAsync(() => Terminals() == 1);

        // 2. the supported app comes to the front: the same generation is evaluated, protected and written
        rig.Capture.Snapshot = ChatGpt;
        rig.Processor.ResultToReturn = new ClipboardPrivacyProcessingResult(1, 0, 1, 0, 0);
        rig.Processor.WritePlanToReturn = new ClipboardWritePlan("[synthetic replacement]");
        rig.Writes.NextResult = ClipboardWriteResult.Success(7);
        rig.Trigger.Raise(signalId: 11);
        await WaitUntilAsync(() => Terminals() == 2);

        // 3. a further switch finds the generation already evaluated: nothing more happens
        rig.Trigger.Raise(signalId: 12);
        await Task.Delay(150);
        rig.Coordinator.Stop();

        return new Observed(
            rig.Transport.CallLog.ToArray(), rig.Writes.CallLog.Concat(rig.Writes.ReceivedReplacementTexts).ToArray(), rig.Processor.CallCount,
            rig.Lifecycle.CurrentGeneration, rig.Capture.TotalCalls,
            rig.Events.Where(e => (int)e.Stage <= (int)ClipboardDiagnosticStage.AttemptTerminal).Select(Project).ToArray());
    }

    [Fact]
    public async Task ProtectionBehavior_IsIdentical_WithIntakeDiagnosticsOnAndOff()
    {
        var off = await RunScriptAsync(intakeDiagnostics: false);
        var on = await RunScriptAsync(intakeDiagnostics: true);

        Assert.Equal(off.Reads, on.Reads);                         // the same clipboard reads
        Assert.Equal(off.Writes, on.Writes);                       // the same writes, with the same replacement text
        Assert.Equal(off.ProcessorCalls, on.ProcessorCalls);
        Assert.Equal(off.Generation, on.Generation);
        Assert.Equal(off.CaptureCalls, on.CaptureCalls);           // one capture per attempt either way
        Assert.Equal(off.LegacyEvents, on.LegacyEvents);           // the pre-existing diagnostic trace is unchanged
        Assert.Equal(1, on.ProcessorCalls);
        Assert.Single(on.Writes, w => w == "[synthetic replacement]");
    }

    // ============================================================ the recorded log is not sensitive

    [Fact]
    public async Task RecordedLog_ContainsOnlyNamesAndNumbers_NeverTheClipboardTextOrAnythingDerivedFromIt()
    {
        const string sentinel = "RAW-DIAGNOSTIC-SENTINEL-739284";
        var path = Path.Combine(Path.GetTempPath(), $"privon-diag03-test-{Guid.NewGuid():N}.log");
        try
        {
            var recorder = new FileClipboardDiagnosticRecorder(path);
            var rig = CreateRig(intakeDiagnostics: true, recorder);
            rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(5, true, $"{sentinel} 010-1234-5678"));
            rig.Processor.ResultToReturn = new ClipboardPrivacyProcessingResult(1, 0, 1, 0, 0);
            rig.Processor.WritePlanToReturn = new ClipboardWritePlan($"{sentinel} [전화번호1]");
            rig.Writes.NextResult = ClipboardWriteResult.Success(7);

            rig.Transport.RaiseChanged(TextNotification);
            rig.Trigger.Raise(signalId: 21);
            await WaitUntilAsync(() => rig.Writes.CallCount >= 1);
            await Task.Delay(100);
            rig.Coordinator.Stop();

            // a Windows-layer foreground observation goes through the same file
            recorder.RecordForegroundEvent(new ForegroundMonitorDiagnosticEvent(
                21, ForegroundMonitorDiagnosticKind.SignalDelivered, System.Diagnostics.Stopwatch.GetTimestamp(), 4, 4, 0, 0x10F2, 123456, 99, false));
            recorder.Dispose();

            var lines = File.ReadAllLines(path);
            Assert.NotEmpty(lines);
            Assert.DoesNotContain(sentinel, string.Join('\n', lines));
            Assert.DoesNotContain("010-1234-5678", string.Join('\n', lines));
            Assert.DoesNotContain("[전화번호1]", string.Join('\n', lines));

            var token = new Regex(@"^[A-Za-z]+=[A-Za-z0-9:.\-+_]*$");
            var allowedPrefix = new Regex(@"^(app|windows|write|fg)\|");
            foreach (var line in lines)
            {
                Assert.Matches(allowedPrefix, line);
                foreach (var part in line[(line.IndexOf('|') + 1)..].Split('|'))
                    Assert.Matches(token, part);
                Assert.DoesNotMatch(new Regex(@"[0-9a-fA-F]{24,}"), line);          // no hash-like token
            }

            Assert.Contains(lines, l => l.StartsWith("fg|") && l.Contains("kind=SignalDelivered") && l.Contains("signal=21"));
            Assert.Contains(lines, l => l.StartsWith("app|") && l.Contains("stage=ForegroundSignalReceived") && l.Contains("signal=21"));
            Assert.Contains(lines, l => l.StartsWith("app|") && l.Contains("stage=ClaimAttempted") && l.Contains("claimSucceeded=True"));
        }
        finally
        {
            try { File.Delete(path); } catch { /* best-effort test cleanup only */ }
        }
    }

    [Fact]
    public void EveryRecordedLineCarriesOneMonotonicClock_IncludingTheWindowsAndWriteSchemas()
    {
        var path = Path.Combine(Path.GetTempPath(), $"privon-diag03-test-{Guid.NewGuid():N}.log");
        try
        {
            var recorder = new FileClipboardDiagnosticRecorder(path);
            recorder.RecordWindowsEvent(new ClipboardMonitorDiagnosticEvent(1, ClipboardMonitorDiagnosticKind.NativeNotificationReceived, 5, true));
            recorder.Record(ClipboardDiagnosticEvent.AttemptTerminal(1, ClipboardDiagnosticTerminalReason.Success));
            recorder.RecordForegroundEvent(new ForegroundMonitorDiagnosticEvent(
                1, ForegroundMonitorDiagnosticKind.SignalDequeued, System.Diagnostics.Stopwatch.GetTimestamp(), 1, 1, 0, 0, 0, 0, false));
            recorder.Dispose();

            var lines = File.ReadAllLines(path);
            Assert.Equal(3, lines.Length);
            var windows = Assert.Single(lines, l => l.StartsWith("windows|"));
            Assert.Matches(new Regex(@"^windows\|monoUs=[1-9][0-9]*\|"), windows);
            Assert.Contains(lines, l => l.StartsWith("app|") && l.Contains("|monoUs="));
            Assert.Contains(lines, l => l.StartsWith("fg|monoUs="));
        }
        finally
        {
            try { File.Delete(path); } catch { /* best-effort test cleanup only */ }
        }
    }

    [Fact]
    public void NewEventFields_AreEnumsNumbersAndFlagsOnly()
    {
        var added = new[]
        {
            nameof(ClipboardDiagnosticEvent.MonotonicTicks), nameof(ClipboardDiagnosticEvent.Trigger), nameof(ClipboardDiagnosticEvent.ItemId),
            nameof(ClipboardDiagnosticEvent.SignalId), nameof(ClipboardDiagnosticEvent.PendingBeforeWrite), nameof(ClipboardDiagnosticEvent.PackageIdentity),
            nameof(ClipboardDiagnosticEvent.CaptureFailure), nameof(ClipboardDiagnosticEvent.AuthorizationKind), nameof(ClipboardDiagnosticEvent.GateRejection),
            nameof(ClipboardDiagnosticEvent.ClaimSucceeded), nameof(ClipboardDiagnosticEvent.ClaimFailure), nameof(ClipboardDiagnosticEvent.EvaluationStateObserved),
            nameof(ClipboardDiagnosticEvent.CurrentGenerationAfter), nameof(ClipboardDiagnosticEvent.IntakeEnd),
        };

        foreach (var name in added)
        {
            var type = typeof(ClipboardDiagnosticEvent).GetProperty(name)!.PropertyType;
            var underlying = Nullable.GetUnderlyingType(type) ?? type;
            Assert.True(underlying.IsEnum || underlying == typeof(long) || underlying == typeof(int) || underlying == typeof(bool), $"{name} is {type}");
        }
    }

    // ============================================================ wiring

    [Fact]
    public void ClipboardForegroundTrigger_ExposesTheMonitorsSignalId()
    {
        var trigger = new ClipboardForegroundTrigger(new ForegroundChangeMonitor());
        Assert.IsAssignableFrom<IForegroundSignalIdSource>(trigger);
        Assert.Equal(0, trigger.CurrentSignalId);                  // no diagnostic subscriber, nothing delivered
    }

    [Fact]
    public void RealLifecycle_ExposesItsEvaluationStateReadOnly()
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        IClipboardEvaluationStateProbe probe = lifecycle;
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, probe.EvaluationState);
        Assert.True(lifecycle.TryBeginEvaluation(0));
        Assert.Equal(ClipboardEvaluationState.InProgress, probe.EvaluationState);
        lifecycle.CompleteEvaluation(0);
        Assert.Equal(ClipboardEvaluationState.Evaluated, probe.EvaluationState);
        lifecycle.AdvanceOnClipboardNotification();
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, probe.EvaluationState);
    }

    private static string TempRoot() => Path.Combine(Path.GetTempPath(), $"privon-diag03-composition-{Guid.NewGuid():N}");

    private static object? Field(object target, string name) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.GetValue(target);

    [Fact]
    public void Composition_WiresTheForegroundMonitorAndTheCoordinator_OnlyWhenDiagnosticsAreEnabled()
    {
        var root = TempRoot();
        var tempBefore = Directory.GetFiles(Path.GetTempPath(), "privon-diagnostic-*.log").ToHashSet();
        try
        {
            var offMonitor = new ForegroundChangeMonitor();
            using (var off = new PrivonAppComposition(root + "-off", new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), offMonitor, enableDiagnostics: false))
            {
                off.Start();
                Assert.Null(Field(offMonitor, "DiagnosticObserved"));
                Assert.Equal(false, Field(Field(off, "_coordinator")!, "_intakeDiagnostics"));
            }

            var onMonitor = new ForegroundChangeMonitor();
            using (var on = new PrivonAppComposition(root + "-on", new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), onMonitor, enableDiagnostics: true))
            {
                on.Start();
                var subscribers = Assert.IsAssignableFrom<MulticastDelegate>(Field(onMonitor, "DiagnosticObserved"));
                Assert.Single(subscribers.GetInvocationList());
                Assert.Equal(true, Field(Field(on, "_coordinator")!, "_intakeDiagnostics"));
            }
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), "privon-diagnostic-*.log").Except(tempBefore))
            {
                try { File.Delete(file); } catch { /* best-effort test cleanup only */ }
            }

            foreach (var dir in new[] { root + "-off", root + "-on" })
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* best-effort test cleanup only */ }
            }
        }
    }
}
