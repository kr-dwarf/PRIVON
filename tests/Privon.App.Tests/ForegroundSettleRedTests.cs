using System.Reflection;
using Privon.App;
using Privon.Core;
using Privon.Windows;

namespace Privon.App.Tests;

// 041-JP-TRIGGER-07 -- TEST-FIRST / RED ONLY.
//
// The race observed in TRIGGER-05: the foreground hook announced ChatGPT, but the first foreground capture (about 1 ms later) still returned the previous window
// (Notepad). The foreground-triggered (F) attempt ended as "unauthorized", no further foreground signal ever came, and the copied text was never evaluated.
//
// These tests define, BEFORE any implementation, when a short, count-bounded re-evaluation of the foreground may start, when it MUST stop, and what it may never do.
// They use only hand-written, OS-free doubles: no real clipboard, window, hook or timer is touched, and no product API is added or assumed.
//
// Design contract being pinned (from the TRIGGER-06 design; all numbers are COUNTS, never a wall-clock promise):
//   * only a foreground-triggered (F) item whose first capture is not authorized may start a re-evaluation; a clipboard-triggered item never does;
//   * only while the generation that was current when the F item began is still current AND still not evaluated; when the evaluation state cannot be
//     queried, there is NO re-evaluation (the state is never assumed);
//   * at most 3 re-captures, each preceded by one short delay request (<= 100 ms) through the existing IClipboardRetryDelay seam;
//   * before every re-capture: coordinator still running, generation unchanged; after it: a resolved capture that differs from the previous resolved,
//     unauthorized capture means the user moved on -> stop;
//   * authorization is ONLY a fresh capture plus the unchanged TargetGate; the clipboard is read only for an authorized fresh capture, the claim is for the
//     generation the attempt began with, and the final guarded read / write keep their own checks;
//   * on the re-evaluated path, a read whose clipboard sequence differs from the sequence of the notification that created the generation is abandoned.
//
// Each test states in its comment whether it is RED today (it fails because the behavior does not exist) or an ALREADY_GREEN pin of a boundary the future
// implementation must not cross.
public class ForegroundSettleRedTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    private static readonly ForegroundTargetSnapshot ChatGpt = new(IsResolved: true, ProcessId: 2716, ProcessName: "ChatGPT",
        PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");
    private static readonly ForegroundTargetSnapshot Notepad = new(IsResolved: true, ProcessId: 11664, ProcessName: "Notepad",
        PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "Microsoft.WindowsNotepad_8wekyb3d8bbwe");
    private static readonly ForegroundTargetSnapshot Explorer = new(IsResolved: true, ProcessId: 17300, ProcessName: "explorer",
        PackageIdentity: PackageIdentityResolution.NoPackage);
    private static readonly ForegroundTargetSnapshot Unresolved = default;

    // Windows the (synthetic) hook can announce, and who owns them.
    private const long ChatGptWindow = 131464;
    private const long NotepadWindow = 198320;
    private const long ExplorerWindow = 67222;
    private const long SpoofWindow = 555001;          // owned by a process NAMED ChatGPT with the wrong package family
    private const long ClaudeLikeWindow = 555002;     // an unpackaged "claude": a hint can never prove its signature
    private const long SamePidWindow = 555003;        // owned by the very process the (glitchy) unauthorized capture already reported
    private const long UnknownWindow = 999;           // the owner cannot be resolved (window gone)
    private const long ThrowingWindow = 555004;       // resolving the owner throws

    private static readonly ForegroundTargetSnapshot SpoofedChatGpt = new(IsResolved: true, ProcessId: 3000, ProcessName: "ChatGPT",
        PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "Other.Family_abc");
    private static readonly ForegroundTargetSnapshot ClaudeLike = new(IsResolved: true, ProcessId: 3100, ProcessName: "claude",
        PackageIdentity: PackageIdentityResolution.NoPackage);
    private static readonly ForegroundTargetSnapshot ChatGptWithoutPackage = new(IsResolved: true, ProcessId: 2716, ProcessName: "ChatGPT",
        PackageIdentity: PackageIdentityResolution.Unresolved);

    private const string Replacement = "[synthetic replacement]";

    private static ClipboardChangeNotification Copy(uint sequence) => new(sequence, HasReliableSequence: true, HasUnicodeText: true);

    // Returns the n-th scripted snapshot for the n-th Capture() call (0-based, across ALL items of the coordinator: the clipboard item that seeds the pending
    // generation is call 0, the foreground item's first capture is call 1, its re-captures follow).
    private class ScriptedCapture(Func<int, ForegroundTargetSnapshot> script) : IForegroundTargetCapture
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        public ForegroundTargetSnapshot Capture()
        {
            int index = Interlocked.Increment(ref _calls) - 1;
            return script(index);
        }
    }

    // The same, plus the optional "who owns this window" seam.
    private sealed class ScriptedCaptureWithOwners(Func<int, ForegroundTargetSnapshot> script) : ScriptedCapture(script), IForegroundWindowOwnerResolver
    {
        private int _resolves;
        public int ResolveCalls => Volatile.Read(ref _resolves);

        public ForegroundTargetSnapshot ResolveWindowOwner(long window)
        {
            Interlocked.Increment(ref _resolves);
            return window switch
            {
                ChatGptWindow => ChatGpt,
                NotepadWindow => Notepad,
                ExplorerWindow => Explorer,
                SpoofWindow => SpoofedChatGpt,
                ClaudeLikeWindow => ClaudeLike,
                SamePidWindow => ChatGpt,
                ThrowingWindow => throw new InvalidOperationException("synthetic resolver failure"),
                _ => default,
            };
        }
    }

    // The foreground trigger of the existing diagnostic seam: payload-free, plus the (hook-derived) signal id the coordinator may read. Nothing in it can
    // approve a target.
    private abstract class TestTrigger : IClipboardForegroundTrigger
    {
        public event EventHandler? Changed;
        public void Start() { }
        public void Stop() { }

        protected void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

        public abstract void Raise(long signalId = 1, long? announcedWindow = null);
    }

    // A trigger WITHOUT the hint seam (a foreground signal that cannot say which window was announced).
    private sealed class PlainTrigger : TestTrigger
    {
        public override void Raise(long signalId = 1, long? announcedWindow = null) => RaiseChanged();
    }

    // A trigger with the hint seam: by default every signal announces the ChatGPT window.
    private sealed class SignalTrigger : TestTrigger, IForegroundSignalIdSource, IForegroundSignalHint
    {
        public long CurrentSignalId { get; private set; }
        public long AnnouncedWindow { get; set; }

        public override void Raise(long signalId = 1, long? announcedWindow = null)
        {
            CurrentSignalId = signalId;
            AnnouncedWindow = announcedWindow ?? ChatGptWindow;
            RaiseChanged();
        }
    }

    private sealed class Rig
    {
        public required ClipboardPrivacyCoordinator Coordinator { get; init; }
        public required FakeClipboardReadTransport Transport { get; init; }
        public required ScriptedCapture Capture { get; init; }
        public required FakeClipboardPrivacyProcessor Processor { get; init; }
        public required FakeClipboardWriteTransport Writes { get; init; }
        public required TestTrigger Trigger { get; init; }
        public required ClipboardOperationGate Gate { get; init; }
        public required FakeClipboardRetryDelay RetryDelay { get; init; }
        public ClipboardDecisionScopeLifecycle? Lifecycle { get; init; }
        public FakeClipboardNotificationLifecycle? FakeLifecycle { get; init; }
        public FakeWebClipboardAuthorizationSource? Web { get; init; }
        public FakeClipboardDiagnosticRecorder? Diagnostics { get; init; }
        public ClipboardProtectionStatusTracker? Tracker { get; init; }
    }

    private static Rig CreateRig(
        Func<int, ForegroundTargetSnapshot> script, bool fakeLifecycle = false, bool blockDelays = false, bool withWebSource = false, TimeSpan? stopTimeout = null,
        bool providesHint = true, bool providesOwners = true, bool intakeDiagnostics = false, bool withStatusTracker = false, Func<bool>? isPaused = null)
    {
        var transport = new FakeClipboardReadTransport
        {
            NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(296, true, "synthetic clipboard text")),
        };
        ScriptedCapture capture = providesOwners ? new ScriptedCaptureWithOwners(script) : new ScriptedCapture(script);
        var processor = new FakeClipboardPrivacyProcessor
        {
            ResultToReturn = new ClipboardPrivacyProcessingResult(1, 0, 1, 0, 0),
            WritePlanToReturn = new ClipboardWritePlan(Replacement),
        };
        var writes = new FakeClipboardWriteTransport { NextResult = ClipboardWriteResult.Success(7) };
        var gate = new ClipboardOperationGate();
        TestTrigger trigger = providesHint ? new SignalTrigger() : new PlainTrigger();
        var diagnostics = new FakeClipboardDiagnosticRecorder();   // legacy trace is always recorded; only the intake observations depend on the flag
        // 041-JP-TRIGGER-10: optionally the REAL status tracker (watchdog off) in front of the fake recorder, so the displayed protection state can be observed.
        var tracker = withStatusTracker ? new ClipboardProtectionStatusTracker(diagnostics, Timeout.InfiniteTimeSpan) : null;
        var retry = new FakeClipboardRetryDelay { BlockUntilReleased = blockDelays };
        var web = withWebSource ? new FakeWebClipboardAuthorizationSource() : null;

        ClipboardDecisionScopeLifecycle? lifecycle = null;
        FakeClipboardNotificationLifecycle? fake = null;
        IClipboardNotificationLifecycle notification;
        IClipboardDecisionSessionPublisher publisher;
        if (fakeLifecycle)
        {
            fake = new FakeClipboardNotificationLifecycle();
            notification = fake;
            publisher = new FakeClipboardDecisionSessionPublisher();
        }
        else
        {
            lifecycle = new ClipboardDecisionScopeLifecycle();
            notification = lifecycle;
            publisher = new ClipboardDecisionSessionPublisher(lifecycle);
        }

        var coordinator = new ClipboardPrivacyCoordinator(
            transport, capture, processor, writes, notification, publisher, gate,
            new FakeClipboardComposerVerificationHandoff(), new FakeClipboardComposerVerificationInvalidation(),
            stopTimeoutOverride: stopTimeout, diagnostics: (IClipboardDiagnosticRecorder?)tracker ?? diagnostics, foregroundTrigger: trigger, retryDelay: retry, webAuthorizationSource: web,
            intakeDiagnostics: intakeDiagnostics, isPaused: isPaused);
        coordinator.Start();

        return new Rig
        {
            Coordinator = coordinator, Transport = transport, Capture = capture, Processor = processor, Writes = writes, Trigger = trigger,
            Gate = gate, RetryDelay = retry, Lifecycle = lifecycle, FakeLifecycle = fake, Web = web, Diagnostics = diagnostics, Tracker = tracker,
        };
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? WaitTimeout);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("Condition was not met within the timeout.");
            await Task.Delay(10);
        }
    }

    // The worker holds the operation gate for a whole attempt, so acquiring it proves the attempt that was running has ended.
    private static async Task QuiesceAsync(Rig rig)
    {
        await rig.Gate.WaitAsync();
        rig.Gate.Release();
    }

    // A copy made while an unsupported app is in front: capture call 0, unauthorized, generation 1 stays pending (NotEvaluated).
    private static async Task SeedPendingCopyAsync(Rig rig, uint sequence = 296)
    {
        rig.Transport.RaiseChanged(Copy(sequence));
        await WaitUntilAsync(() => rig.Capture.Calls >= 1);
        await QuiesceAsync(rig);
    }

    // The foreground signal after the seed: the F item's FIRST capture is call 1.
    private static async Task RaiseForegroundAndSettleAsync(Rig rig)
    {
        rig.Trigger.Raise();
        await WaitUntilAsync(() => rig.Capture.Calls >= 2);
        await QuiesceAsync(rig);
    }

    // ============================================================================================================ R1 -- RED
    // The first F capture still returns Notepad; a later capture returns ChatGPT. Without any further foreground signal the pending generation must be evaluated,
    // protected and written -- and only ever for the fresh, authorized capture.
    [Theory]
    [InlineData(0)]   // the very first re-capture already sees ChatGPT (the TRIGGER-05 shape: ~1 ms too early)
    [InlineData(1)]
    [InlineData(2)]   // the last re-capture inside the bound
    public async Task R1_ForegroundThatSettlesAfterTheSignal_IsEvaluatedWithoutAnotherSignal(int staleRetries)
    {
        var rig = CreateRig(i => i < 2 + staleRetries ? Notepad : ChatGpt);
        await SeedPendingCopyAsync(rig);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Transport.ReadCallCount);                                       // RED today: 0 -- the attempt ended at the first unauthorized capture
        Assert.All(rig.Transport.ReceivedExpectedTargets, t => Assert.Equal("ChatGPT", t.ProcessName));   // never read for Notepad
        Assert.Equal(1, rig.Processor.CallCount);
        Assert.Equal([Replacement], rig.Writes.ReceivedReplacementTexts);
        Assert.All(rig.Writes.ReceivedExpectedTargets, t => Assert.Equal("ChatGPT", t.ProcessName));
        Assert.Equal(staleRetries + 1, rig.RetryDelay.CallCount);                           // one delay request per re-capture
        Assert.Equal(1, rig.Lifecycle!.CurrentGeneration);                                  // the re-evaluation never advances the generation
        Assert.Equal(ClipboardEvaluationState.Evaluated, rig.Lifecycle.EvaluationState);
    }

    // ============================================================================================================ R2 -- RED
    // However the foreground behaves, the re-evaluation is bounded by COUNT (3 re-captures), reads nothing, claims nothing, and leaves the coordinator healthy.
    // The bound is deliberately not a time promise: each capture / authorization can take far longer than the requested delay.
    [Theory]
    [InlineData("always-notepad")]
    [InlineData("always-unresolved")]
    [InlineData("notepad-and-unresolved-alternating")]
    [InlineData("chatgpt-only-after-the-bound")]        // ChatGPT appears at the 4th re-capture: one too late, must NOT be evaluated
    public async Task R2_AForegroundThatNeverSettlesInTime_StopsAfterAtMostThreeRecapturesWithoutReading(string kind)
    {
        int healed = 0;
        ForegroundTargetSnapshot Script(int i)
        {
            if (Volatile.Read(ref healed) == 1) return ChatGpt;
            return kind switch
            {
                "always-notepad" => Notepad,
                "always-unresolved" => i == 0 ? Notepad : Unresolved,
                "notepad-and-unresolved-alternating" => i == 0 || i % 2 == 1 ? Notepad : Unresolved,
                "chatgpt-only-after-the-bound" => i < 5 ? Notepad : ChatGpt,     // call 1 = first F capture, calls 2..4 = re-captures 1..3, call 5 = re-capture 4
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
        }

        var rig = CreateRig(Script);
        await SeedPendingCopyAsync(rig);
        await RaiseForegroundAndSettleAsync(rig);

        Assert.InRange(rig.RetryDelay.CallCount, 1, 3);                                     // RED today: 0 -- no re-evaluation exists
        Assert.All(rig.RetryDelay.RequestedDurations, d => Assert.InRange(d, TimeSpan.Zero, TimeSpan.FromMilliseconds(100)));
        Assert.True(rig.Capture.Calls <= 1 + 1 + 3, "one seed capture + one first F capture + at most three re-captures");
        if (kind == "always-notepad")
        {
            Assert.Equal(3, rig.RetryDelay.CallCount);
            Assert.Equal(5, rig.Capture.Calls);
        }

        Assert.Equal(0, rig.Transport.ReadCallCount);                                       // an unauthorized foreground is never read
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);   // never claimed

        // the coordinator is idle and healthy: a later foreground signal on a settled ChatGPT is evaluated normally
        Volatile.Write(ref healed, 1);
        rig.Trigger.Raise(2);
        await WaitUntilAsync(() => rig.Processor.CallCount >= 1);
        rig.Coordinator.Stop();
        Assert.Equal(1, rig.Processor.CallCount);
    }

    // ============================================================================================================ R3 -- RED
    // A new copy during the wait supersedes the old evaluation: the stale attempt must stop BEFORE it captures again, and only the new generation is read.
    [Fact]
    public async Task R3_ANewCopyDuringTheWait_StopsTheOldEvaluation_AndOnlyTheNewGenerationIsRead()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt, blockDelays: true);
        await SeedPendingCopyAsync(rig, 296);

        rig.Trigger.Raise();
        Assert.True(rig.RetryDelay.WaitUntilEntered(TimeSpan.FromSeconds(1)),
            "an unauthorized F capture with a pending generation must request a short delay before re-capturing");      // RED today

        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(300, true, "synthetic newer clipboard text"));
        rig.Transport.RaiseChanged(Copy(300));                                              // generation 2, queued behind the waiting attempt
        rig.RetryDelay.ReleaseAll();

        await WaitUntilAsync(() => rig.Processor.CallCount >= 1);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(2, rig.Lifecycle!.CurrentGeneration);
        Assert.Equal(1, rig.Transport.ReadCallCount);                                       // the stale attempt did not read
        Assert.Equal(300u, Assert.Single(rig.Processor.ReceivedSnapshots).SequenceNumber);  // only the new copy was evaluated
        Assert.Equal(3, rig.Capture.Calls);                                                 // seed, first F capture, and the NEW generation's own capture: the stale attempt made no re-capture
    }

    // ============================================================================================================ R4 -- RED
    // The foreground moves on to a different, unrelated, unsupported app: the old evaluation stops. That move has its own signal.
    [Fact]
    public async Task R4_AnUnrelatedForegroundSwitchDuringTheWait_StopsTheOldEvaluation()
    {
        var rig = CreateRig(i => i switch { 0 => Notepad, 1 => Notepad, 2 => Explorer, _ => ChatGpt });
        await SeedPendingCopyAsync(rig);
        await RaiseForegroundAndSettleAsync(rig);

        Assert.Equal(1, rig.RetryDelay.CallCount);                                          // RED today: 0 -- the wait itself does not exist yet
        Assert.Equal(3, rig.Capture.Calls);                                                 // seed, first F capture, ONE re-capture (Explorer) -- then stop, not a fourth capture
        Assert.Equal(0, rig.Transport.ReadCallCount);                                       // ChatGPT in the script is never reached by the stale attempt
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);

        // a genuinely new foreground signal (now on ChatGPT) evaluates the still-pending generation by the ordinary path
        rig.Trigger.Raise(2);
        await WaitUntilAsync(() => rig.Processor.CallCount >= 1);
        rig.Coordinator.Stop();
        Assert.Equal(1, rig.Processor.CallCount);
    }

    // ============================================================================================================ R5 -- ALREADY_GREEN pins
    // Nothing is pending: the generation was already evaluated. The foreground signal must neither wait nor read, however the foreground behaves.
    // (Green today only because no re-evaluation exists; it must stay green once one does.)
    [Fact]
    public async Task R5a_AnAlreadyEvaluatedGeneration_NeverStartsAReEvaluation_AndIsNeverRead()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt);
        await SeedPendingCopyAsync(rig);
        Assert.True(rig.Lifecycle!.TryBeginEvaluation(1));
        rig.Lifecycle.CompleteEvaluation(1);                                                // evaluated by somebody else

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(0, rig.RetryDelay.CallCount);
        Assert.Equal(2, rig.Capture.Calls);                                                 // seed + the first F capture only
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
    }

    // The evaluation state cannot be queried (the lifecycle offers no read-only state view): it is NEVER assumed to be "not evaluated". No re-evaluation.
    [Fact]
    public async Task R5b_WhenTheEvaluationStateCannotBeQueried_NoReEvaluationStarts()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt, fakeLifecycle: true);
        Assert.False((object?)rig.FakeLifecycle is IClipboardEvaluationStateProbe, "the fake must stay a lifecycle WITHOUT a state view for this pin to mean something");
        await SeedPendingCopyAsync(rig);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(0, rig.RetryDelay.CallCount);
        Assert.Equal(2, rig.Capture.Calls);
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.FakeLifecycle!.TryBeginEvaluationCallCount);                    // an unauthorized attempt never even asks for the claim
    }

    // ============================================================================================================ R6 -- ALREADY_GREEN pins
    // An unauthorized foreground is never read and never claimed, no matter how often it is looked at.
    [Fact]
    public async Task R6a_AnUnauthorizedForeground_IsNeverReadNorClaimed()
    {
        var rig = CreateRig(_ => Notepad);
        await SeedPendingCopyAsync(rig);
        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(0, rig.Writes.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);
    }

    // A clipboard-triggered item is never re-evaluated: only the foreground trigger gets the second chance.
    [Fact]
    public async Task R6b_AClipboardTriggeredUnauthorizedItem_NeverStartsAReEvaluation()
    {
        var rig = CreateRig(i => i < 1 ? Notepad : ChatGpt);
        await SeedPendingCopyAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(0, rig.RetryDelay.CallCount);
        Assert.Equal(1, rig.Capture.Calls);
        Assert.Equal(0, rig.Transport.ReadCallCount);
    }

    // PRE06 review M-3: a pause the user asks for during a re-evaluation ends it; nothing is read or written while paused.
    [Fact]
    public async Task R6d_APauseDuringTheReEvaluation_ReadsAndWritesNothing()
    {
        bool paused = false;
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt, blockDelays: true, isPaused: () => Volatile.Read(ref paused));
        await SeedPendingCopyAsync(rig);
        rig.Trigger.Raise();
        Assert.True(rig.RetryDelay.WaitUntilEntered(WaitTimeout));

        Volatile.Write(ref paused, true);
        rig.RetryDelay.BlockUntilReleased = false;
        rig.RetryDelay.ReleaseAll();
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    // Web authorization is not repeated per re-capture: for an always-unauthorized foreground the web source is asked once for the clipboard item and once for the
    // foreground item's first capture -- never again inside a re-evaluation (its challenge can take a second each).
    [Fact]
    public async Task R6c_ReCapturesDoNotRepeatTheWebAuthorization()
    {
        var rig = CreateRig(_ => Notepad, withWebSource: true);
        await SeedPendingCopyAsync(rig);
        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(2, rig.Web!.CallCount);
    }

    // ============================================================================================================ R7 -- RED
    // The re-evaluated path still ends in the unchanged guarded read: when that guard rejects the (fresh) target, the attempt is abandoned -- nothing processed,
    // nothing written, the generation stays claimable by a later trigger, and the guard received the fresh authorized capture.
    [Fact]
    public async Task R7_AGuardedReadThatRejectsTheReEvaluatedTarget_AbandonsWithoutProcessingOrWriting()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.TargetChanged);
        await SeedPendingCopyAsync(rig);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Transport.ReadCallCount);                                       // RED today: 0
        Assert.Equal("ChatGPT", rig.Transport.ReceivedExpectedTargets[0].ProcessName);      // the guard got the fresh capture, not the stale one
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(0, rig.Writes.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);   // abandoned, not completed
        Assert.Equal(1, rig.RetryDelay.CallCount);                                          // TargetChanged is not an autonomous-retry outcome: only the one settle delay
    }

    // ============================================================================================================ R10 -- RED
    // On the re-evaluated path the clipboard must still be the one the notification announced: a read whose sequence differs means a newer change whose own
    // notification has not arrived yet. Abandon -- never process, never write.
    [Fact]
    public async Task R10_AClipboardSequenceThatChangedSinceTheNotification_IsAbandonedWithoutProcessing()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(300, true, "synthetic newer clipboard text"));
        await SeedPendingCopyAsync(rig, sequence: 296);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Transport.ReadCallCount);                                       // RED today: 0
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(0, rig.Writes.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);
    }

    // ============================================================================================================ R8 -- ALREADY_GREEN pins
    // A hook window handle can never approve a target: the authorization inputs carry no window handle at all.
    [Fact]
    public async Task R8a_TheAuthorizationInputs_CarryNoWindowHandle()
    {
        Assert.DoesNotContain(
            typeof(ForegroundTargetSnapshot).GetProperties(),
            p => p.PropertyType == typeof(nint) || p.PropertyType == typeof(IntPtr) || p.Name.Contains("hwnd", StringComparison.OrdinalIgnoreCase)
                 || p.Name.Contains("Handle", StringComparison.OrdinalIgnoreCase));

        var match = typeof(TargetGate).GetMethod(nameof(TargetGate.Match), BindingFlags.Public | BindingFlags.Static)!;
        Assert.Equal([typeof(ForegroundTargetSnapshot)], match.GetParameters().Select(p => p.ParameterType).ToArray());

        var authorize = typeof(ClipboardAuthorizationRouter).GetMethod(nameof(ClipboardAuthorizationRouter.AuthorizeAsync), BindingFlags.Public | BindingFlags.Static)!;
        Assert.Equal(
            [typeof(ForegroundTargetSnapshot), typeof(IWebClipboardAuthorizationSource)],
            authorize.GetParameters().Select(p => p.ParameterType).ToArray());

        Assert.Empty(typeof(IForegroundTargetCapture).GetMethod(nameof(IForegroundTargetCapture.Capture))!.GetParameters());
    }

    // A foreground signal that carries a (hook-derived) id while every capture says Notepad authorizes nothing, however many times it is looked at.
    [Fact]
    public async Task R8b_ASignalThatTheHookAnnouncedAsChatGpt_ButWhoseCapturesSayNotepad_IsNeverApproved()
    {
        var rig = CreateRig(_ => Notepad);
        await SeedPendingCopyAsync(rig);

        rig.Trigger.Raise(signalId: 4);
        await WaitUntilAsync(() => rig.Capture.Calls >= 2);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);
    }

    // ============================================================================================================ R9 -- RED
    // Stop() while the attempt is waiting: the coordinator shuts down normally and makes NO further capture or read once shutdown has begun.
    [Fact]
    public async Task R9_StopWhileWaiting_ShutsDownWithoutAnotherCaptureOrRead()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt, blockDelays: true, stopTimeout: TimeSpan.FromSeconds(3));
        await SeedPendingCopyAsync(rig);

        rig.Trigger.Raise();
        Assert.True(rig.RetryDelay.WaitUntilEntered(TimeSpan.FromSeconds(1)),
            "an unauthorized F capture with a pending generation must request a short delay before re-capturing");      // RED today

        var stop = Task.Run(rig.Coordinator.Stop);
        await WaitUntilAsync(() => rig.Transport.StopCalled, TimeSpan.FromSeconds(3));       // shutdown has begun (phase left Running)
        rig.RetryDelay.ReleaseAll();                                                         // the delay elapses only now

        await stop.WaitAsync(WaitTimeout);   // Stop() must complete
        Assert.Equal(2, rig.Capture.Calls);                                                  // no re-capture after shutdown began
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
    }

    // ============================================================================================================ ARMING (TRIGGER-08 PHASE A)
    // The re-evaluation may start only when the foreground signal can be VERIFIED to be heading for a supported target: the window the hook announced is owned by a
    // process that TargetGate would accept, while the capture says something else. Anything unprovable means: behave as before (no wait, no re-capture, no read).
    // Every test here uses the LAG script (the first F capture is stale, a later one would be ChatGPT) so that a coordinator that re-evaluated every unauthorized
    // foreground signal -- the unsafe shortcut -- would visibly wait, re-capture and read.

    private static Func<int, ForegroundTargetSnapshot> LagScript => i => i < 2 ? Notepad : ChatGpt;

    private static async Task AssertNothingWasReEvaluatedAsync(Rig rig)
    {
        Assert.Equal(0, rig.RetryDelay.CallCount);
        Assert.Equal(2, rig.Capture.Calls);                                                  // seed + the one first F capture
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);
        await Task.CompletedTask;
    }

    // ALREADY_GREEN guard (no re-evaluation exists today): a signal with no hint at all must not be treated as "probably ChatGPT".
    [Fact]
    public async Task A1_ASignalWithoutAnyHintSource_NeverReEvaluates()
    {
        var rig = CreateRig(LagScript, providesHint: false);
        await SeedPendingCopyAsync(rig);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        await AssertNothingWasReEvaluatedAsync(rig);
    }

    // The capture side cannot say who owns a window: the hint cannot be verified, so there is no re-evaluation.
    [Fact]
    public async Task A1b_AHintThatCannotBeResolved_BecauseNoOwnerResolverExists_NeverReEvaluates()
    {
        var rig = CreateRig(LagScript, providesOwners: false);
        await SeedPendingCopyAsync(rig);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        await AssertNothingWasReEvaluatedAsync(rig);
    }

    // ALREADY_GREEN guards: foreground events that are NOT heading for a supported target -- an unrelated unsupported app, a lookalike, an unprovable owner, no window.
    [Theory]
    [InlineData(NotepadWindow)]     // an unrelated unsupported app became foreground
    [InlineData(ExplorerWindow)]    // the shell
    [InlineData(SpoofWindow)]       // a process called ChatGPT with the wrong package family
    [InlineData(ClaudeLikeWindow)]  // unpackaged: the hint carries no signature, so it can never prove a supported target
    [InlineData(UnknownWindow)]     // owner cannot be resolved
    [InlineData(0L)]                // the hook reported no window
    public async Task A2_AForegroundEventNotHeadingForASupportedTarget_NeverReEvaluates(long announcedWindow)
    {
        var rig = CreateRig(LagScript);
        await SeedPendingCopyAsync(rig);

        rig.Trigger.Raise(1, announcedWindow);
        await WaitUntilAsync(() => rig.Capture.Calls >= 2);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        await AssertNothingWasReEvaluatedAsync(rig);
    }

    // A resolver that throws is "cannot tell": fail closed, and the coordinator keeps working.
    [Fact]
    public async Task A3_AResolverThatThrows_FailsClosed_AndTheCoordinatorStaysHealthy()
    {
        var rig = CreateRig(LagScript);
        await SeedPendingCopyAsync(rig);

        rig.Trigger.Raise(1, ThrowingWindow);
        await WaitUntilAsync(() => rig.Capture.Calls >= 2);
        await QuiesceAsync(rig);
        await AssertNothingWasReEvaluatedAsync(rig);

        rig.Trigger.Raise(2, ChatGptWindow);                                                 // a later, verifiable signal is still served
        await WaitUntilAsync(() => rig.Processor.CallCount >= 1);
        rig.Coordinator.Stop();
        Assert.Equal(1, rig.Processor.CallCount);
    }

    // The hint names the very process the (glitchy) unauthorized capture already reported: that is not the lag, so it does not arm.
    [Fact]
    public async Task A4_AHintThatNamesTheSameProcessAsTheUnauthorizedCapture_DoesNotArm()
    {
        var rig = CreateRig(i => i < 2 ? ChatGptWithoutPackage : ChatGpt);
        await SeedPendingCopyAsync(rig);

        rig.Trigger.Raise(1, SamePidWindow);
        await WaitUntilAsync(() => rig.Capture.Calls >= 2);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        await AssertNothingWasReEvaluatedAsync(rig);
    }

    // No reliable clipboard sequence is known for the pending generation: "the same clipboard" cannot be verified, so there is no re-evaluation.
    [Fact]
    public async Task A5_AGenerationWhoseNotificationSequenceIsUnknown_NeverReEvaluates()
    {
        var rig = CreateRig(LagScript);
        rig.Transport.RaiseChanged(new ClipboardChangeNotification(0, HasReliableSequence: false, HasUnicodeText: true));
        await WaitUntilAsync(() => rig.Capture.Calls >= 1);
        await QuiesceAsync(rig);

        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        await AssertNothingWasReEvaluatedAsync(rig);
    }

    // RED: the hint is read ONCE, when the signal's handler runs, and travels in the work item. A later change of the trigger's current value must not change what an
    // already-queued item means. (It is the latest announcement at that moment, not a guaranteed per-event association -- see IForegroundSignalHint.)
    [Fact]
    public async Task A6_TheHintIsTakenWhenTheSignalArrives_NotWhenTheWorkerRuns()
    {
        var rig = CreateRig(LagScript);
        await SeedPendingCopyAsync(rig);

        await rig.Gate.WaitAsync();                                                          // the worker cannot start the item yet
        try
        {
            rig.Trigger.Raise(1, ChatGptWindow);                                             // announced ChatGPT ...
            ((SignalTrigger)rig.Trigger).AnnouncedWindow = NotepadWindow;                    // ... and the trigger's "current" hint changes before the worker looks
        }
        finally
        {
            rig.Gate.Release();
        }

        await WaitUntilAsync(() => rig.Capture.Calls >= 2);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Transport.ReadCallCount);                                        // the queued signal still meant "heading for ChatGPT"
        Assert.Equal(1, rig.Processor.CallCount);
    }

    // ============================================================================================================ DIAGNOSTICS ON / OFF -- same protection
    private sealed record Seen(
        int Reads, string[] Writes, int ProcessorCalls, long[] DelayMs, int Captures, long Generation, ClipboardEvaluationState State, string[] LegacyTrace, int ForegroundCaptures);

    private static string Project(ClipboardDiagnosticEvent e) =>
        $"{e.Stage}|{e.AttemptId}|{e.Terminal}|{e.TargetAuthorized}|{e.TargetProcessName}|{e.ReadOutcome}|{e.WriteOutcome}|{e.CandidateCount}|{e.ProtectCount}|{e.HasWritePlan}|{e.RewriteVerified}";

    private static async Task<Seen> RunLagScenarioAsync(bool intakeDiagnostics)
    {
        var rig = CreateRig(i => i < 3 ? Notepad : ChatGpt, intakeDiagnostics: intakeDiagnostics);
        await SeedPendingCopyAsync(rig);
        await RaiseForegroundAndSettleAsync(rig);
        rig.Coordinator.Stop();

        var trace = rig.Diagnostics!.Events.Where(e => (int)e.Stage <= (int)ClipboardDiagnosticStage.AttemptTerminal).Select(Project).ToArray();
        int foregroundCaptures = rig.Diagnostics.Events.Count(e => e.Stage == ClipboardDiagnosticStage.IntakeCaptured && e.Trigger == ClipboardCoordinatorTriggerKind.ForegroundChanged);
        return new Seen(
            rig.Transport.ReadCallCount, rig.Writes.ReceivedReplacementTexts.ToArray(), rig.Processor.CallCount,
            rig.RetryDelay.RequestedDurations.Select(d => (long)d.TotalMilliseconds).ToArray(), rig.Capture.Calls, rig.Lifecycle!.CurrentGeneration,
            rig.Lifecycle.EvaluationState, trace, foregroundCaptures);
    }

    [Fact]
    public async Task E1_TheReEvaluation_ProtectsIdentically_WithIntakeDiagnosticsOnAndOff()
    {
        var off = await RunLagScenarioAsync(intakeDiagnostics: false);
        var on = await RunLagScenarioAsync(intakeDiagnostics: true);

        Assert.Equal(1, off.Reads);                                                          // RED today: 0
        Assert.Equal(off.Reads, on.Reads);
        Assert.Equal(off.Writes, on.Writes);
        Assert.Equal([Replacement], on.Writes);
        Assert.Equal(off.ProcessorCalls, on.ProcessorCalls);
        Assert.Equal(off.DelayMs, on.DelayMs);                                               // the same waits
        Assert.Equal(off.Captures, on.Captures);                                             // the same number of captures (diagnostics add none)
        Assert.Equal(off.Generation, on.Generation);
        Assert.Equal(off.State, on.State);
        Assert.Equal(off.LegacyTrace, on.LegacyTrace);                                        // the pre-existing diagnostic trace is unchanged
        Assert.Equal(0, off.ForegroundCaptures);                                             // OFF records no intake observation at all
        Assert.Equal(ClipboardEvaluationState.Evaluated, on.State);

        // ON additionally shows every F capture (the first one and the two re-captures); the legacy trace is the same as ever
        Assert.Equal(3, on.ForegroundCaptures);
        Assert.Contains(on.LegacyTrace, line => line.StartsWith("AttemptTerminal|1|Success"));
    }

    // ============================================================================================================ TRIGGER-10 I-2: consecutive announcements
    // Announcements that arrive before an earlier signal is dequeued overwrite one another, so a signal can carry the window of a LATER announcement (the Windows-layer test
    // ForegroundAnnouncementTests shows that). These tests pin what the COORDINATOR does with such signals: nothing here claims that an event is tied to its own window.
    // They show that a wrong or stale hint can only cost a bounded number of captures -- it never reads the clipboard of an unauthorized foreground, never bypasses
    // TargetGate, and the shared DropOldest mailbox keeps the total work bounded.

    private static IReadOnlyList<ClipboardDiagnosticEvent> IntakeEvents(Rig rig, ClipboardDiagnosticStage stage) =>
        rig.Diagnostics!.Events.Where(e => e.Stage == stage).ToArray();

    // Two foreground signals queue up behind a busy worker: DropOldest keeps only the newest, so the bounded re-evaluation happens ONCE, for that item.
    [Fact]
    public async Task I2a_TwoSignalsQueuedBehindABusyWorker_OnlyTheNewestIsProcessed_SoTheBoundedWorkHappensOnce()
    {
        var rig = CreateRig(_ => Notepad, intakeDiagnostics: true);
        await SeedPendingCopyAsync(rig);                                                     // clipboard item: capture 0

        await rig.Gate.WaitAsync();                                                          // the worker dequeues the next item and waits for the gate
        try
        {
            rig.Trigger.Raise(1, NotepadWindow);                                             // X: an unrelated announcement, dequeued and waiting
            await WaitUntilAsync(() => IntakeEvents(rig, ClipboardDiagnosticStage.IntakeDequeued).Count >= 2);
            rig.Trigger.Raise(2, ChatGptWindow);                                             // A: pending
            rig.Trigger.Raise(3, ChatGptWindow);                                             // B: replaces A (DropOldest)
            await WaitUntilAsync(() => IntakeEvents(rig, ClipboardDiagnosticStage.IntakeEnqueued).Count >= 4);
        }
        finally
        {
            rig.Gate.Release();
        }

        await WaitUntilAsync(() => rig.Capture.Calls >= 6);                                  // seed 1 + X 1 + B (first capture + 3 re-captures) 4
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        var enqueued = IntakeEvents(rig, ClipboardDiagnosticStage.IntakeEnqueued);
        Assert.Equal([0, 0, 0, 1], enqueued.Select(e => e.PendingBeforeWrite).ToArray());     // the write of B found A pending: it replaced it
        var itemA = enqueued[2].ItemId;
        Assert.DoesNotContain(itemA, IntakeEvents(rig, ClipboardDiagnosticStage.IntakeDequeued).Select(e => e.ItemId));   // A was never processed

        Assert.Equal(6, rig.Capture.Calls);
        Assert.Equal(3, rig.RetryDelay.CallCount);                                           // one bounded re-evaluation, not two
        Assert.Equal(0, rig.Transport.ReadCallCount);                                        // the foreground never became ChatGPT: nothing was read
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);
    }

    // A newer signal arriving while an item is waiting does NOT cancel that item early (the only stop conditions are shutdown, a newer generation, a different unsupported
    // foreground, and the count): the item finishes its bounded wait, the newer signals wait their turn in the DropOldest mailbox, and each processed item is bounded on its own.
    [Fact]
    public async Task I2b_ASignalArrivingDuringTheWait_WaitsItsTurn_AndEachProcessedItemIsBoundedSeparately()
    {
        var rig = CreateRig(_ => Notepad, blockDelays: true, intakeDiagnostics: true);
        await SeedPendingCopyAsync(rig);

        rig.Trigger.Raise(1, ChatGptWindow);                                                 // A: its first wait is requested and held
        Assert.True(rig.RetryDelay.WaitUntilEntered(TimeSpan.FromSeconds(1)),
            "an unauthorized F capture with a pending generation and a verifiable hint must request a short delay");     // RED/GREEN anchor
        rig.Trigger.Raise(2, ChatGptWindow);                                                 // B: pending behind A
        rig.Trigger.Raise(3, ChatGptWindow);                                                 // C: replaces B

        rig.RetryDelay.BlockUntilReleased = false;                                           // from here on the (fake) waits elapse at once
        rig.RetryDelay.ReleaseAll();

        await WaitUntilAsync(() => rig.Capture.Calls >= 9);                                  // seed 1 + A (1 + 3) + C (1 + 3)
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        var foregroundItems = IntakeEvents(rig, ClipboardDiagnosticStage.IntakeEnqueued).Where(e => e.Trigger == ClipboardCoordinatorTriggerKind.ForegroundChanged).ToArray();
        var itemB = foregroundItems[1].ItemId;
        Assert.DoesNotContain(itemB, IntakeEvents(rig, ClipboardDiagnosticStage.IntakeDequeued).Select(e => e.ItemId));   // B was replaced and never processed

        Assert.Equal(9, rig.Capture.Calls);
        Assert.Equal(6, rig.RetryDelay.CallCount);                                           // 3 for A and 3 for C: bounded per processed item, never cumulative growth
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle!.EvaluationState);
    }

    // ============================================================================================================ TRIGGER-10 I-4: the Limited state after a sequence abandon
    // SequenceChangedSinceNotification is reported to the status tracker as a failed scan (Limited). It must not stay stuck: the notification that explains the changed
    // sequence starts a normal new generation, and a completed scan of that generation releases the failure.

    [Fact]
    public async Task L1_AfterTheSequenceAbandon_ANormalNewGenerationReleasesTheLimitedState()
    {
        var rig = CreateRig(i => i < 2 ? Notepad : ChatGpt, withStatusTracker: true);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(300, true, "synthetic newer clipboard text"));
        await SeedPendingCopyAsync(rig, sequence: 296);

        await RaiseForegroundAndSettleAsync(rig);                                            // re-evaluation reads sequence 300 != 296 -> abandoned
        var limited = rig.Tracker!.Current;
        Assert.Equal(ProtectionState.Limited, limited.State);
        Assert.True(limited.UnresolvedFailure);
        Assert.True(limited.UnprotectedTextMayRemain);
        Assert.False(limited.ClaimsProtected);
        Assert.Equal(0, rig.Processor.CallCount);

        // the notification that explains sequence 300 arrives: an ordinary new generation on the (authorized) foreground
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(310, true, "synthetic clipboard text"));
        rig.Transport.RaiseChanged(Copy(310));
        await WaitUntilAsync(() => rig.Processor.CallCount >= 1);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        var released = rig.Tracker.Current;
        Assert.Equal(ProtectionState.Verified, released.State);
        Assert.False(released.UnresolvedFailure);
        Assert.True(released.ClaimsProtected);
        Assert.False(released.UnprotectedTextMayRemain);
        Assert.True(released.CompletedAttempts > limited.CompletedAttempts);
        Assert.Equal(2, rig.Lifecycle!.CurrentGeneration);
    }

    // A copy on an UNSUPPORTED app afterwards scans nothing, so by the tracker's own design (a failure is released only by a COMPLETED scan) the Limited state stays --
    // and is released as soon as that generation is really scanned on a supported foreground.
    [Fact]
    public async Task L2_ACopyOnAnUnsupportedAppKeepsTheLimitedState_UntilAScanCompletes()
    {
        int chatGptNow = 0;
        var rig = CreateRig(i => i < 2 ? Notepad : i == 2 ? ChatGpt : (Volatile.Read(ref chatGptNow) == 1 ? ChatGpt : Notepad), withStatusTracker: true);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(300, true, "synthetic newer clipboard text"));
        await SeedPendingCopyAsync(rig, sequence: 296);
        await RaiseForegroundAndSettleAsync(rig);
        Assert.Equal(ProtectionState.Limited, rig.Tracker!.Current.State);

        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(310, true, "synthetic clipboard text"));
        rig.Transport.RaiseChanged(Copy(310));                                               // copied while Notepad is in front
        await WaitUntilAsync(() => rig.Capture.Calls >= 4);
        await QuiesceAsync(rig);

        var stillLimited = rig.Tracker.Current;
        Assert.Equal(ProtectionState.Limited, stillLimited.State);                           // nothing was scanned: the failure is NOT released
        Assert.True(stillLimited.UnresolvedFailure);
        Assert.Equal(UnscannedReason.UnsupportedTarget, stillLimited.LastNotScanned);
        Assert.Equal(0, rig.Processor.CallCount);

        Volatile.Write(ref chatGptNow, 1);
        rig.Trigger.Raise(2);                                                                // the user switches to ChatGPT (stable): the pending generation is scanned
        await WaitUntilAsync(() => rig.Processor.CallCount >= 1);
        await QuiesceAsync(rig);
        rig.Coordinator.Stop();

        var released = rig.Tracker.Current;
        Assert.Equal(ProtectionState.Verified, released.State);
        Assert.False(released.UnresolvedFailure);
        Assert.Equal(UnscannedReason.None, released.LastNotScanned);
    }
}
