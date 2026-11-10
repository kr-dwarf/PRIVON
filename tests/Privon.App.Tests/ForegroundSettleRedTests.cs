using System.Reflection;
using Privon.App;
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

    private const string Replacement = "[synthetic replacement]";

    private static ClipboardChangeNotification Copy(uint sequence) => new(sequence, HasReliableSequence: true, HasUnicodeText: true);

    // Returns the n-th scripted snapshot for the n-th Capture() call (0-based, across ALL items of the coordinator: the clipboard item that seeds the pending
    // generation is call 0, the foreground item's first capture is call 1, its re-captures follow).
    private sealed class ScriptedCapture(Func<int, ForegroundTargetSnapshot> script) : IForegroundTargetCapture
    {
        private int _calls;
        public int Calls => Volatile.Read(ref _calls);

        public ForegroundTargetSnapshot Capture()
        {
            int index = Interlocked.Increment(ref _calls) - 1;
            return script(index);
        }
    }

    // The foreground trigger of the existing diagnostic seam: payload-free, plus the (hook-derived) signal id the coordinator may read. Nothing in it can
    // approve a target.
    private sealed class SignalTrigger : IClipboardForegroundTrigger, IForegroundSignalIdSource
    {
        public event EventHandler? Changed;
        public long CurrentSignalId { get; private set; }
        public void Start() { }
        public void Stop() { }

        public void Raise(long signalId = 1)
        {
            CurrentSignalId = signalId;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class Rig
    {
        public required ClipboardPrivacyCoordinator Coordinator { get; init; }
        public required FakeClipboardReadTransport Transport { get; init; }
        public required ScriptedCapture Capture { get; init; }
        public required FakeClipboardPrivacyProcessor Processor { get; init; }
        public required FakeClipboardWriteTransport Writes { get; init; }
        public required SignalTrigger Trigger { get; init; }
        public required ClipboardOperationGate Gate { get; init; }
        public required FakeClipboardRetryDelay RetryDelay { get; init; }
        public ClipboardDecisionScopeLifecycle? Lifecycle { get; init; }
        public FakeClipboardNotificationLifecycle? FakeLifecycle { get; init; }
        public FakeWebClipboardAuthorizationSource? Web { get; init; }
    }

    private static Rig CreateRig(
        Func<int, ForegroundTargetSnapshot> script, bool fakeLifecycle = false, bool blockDelays = false, bool withWebSource = false, TimeSpan? stopTimeout = null)
    {
        var transport = new FakeClipboardReadTransport
        {
            NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(296, true, "synthetic clipboard text")),
        };
        var capture = new ScriptedCapture(script);
        var processor = new FakeClipboardPrivacyProcessor
        {
            ResultToReturn = new ClipboardPrivacyProcessingResult(1, 0, 1, 0, 0),
            WritePlanToReturn = new ClipboardWritePlan(Replacement),
        };
        var writes = new FakeClipboardWriteTransport { NextResult = ClipboardWriteResult.Success(7) };
        var gate = new ClipboardOperationGate();
        var trigger = new SignalTrigger();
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
            stopTimeoutOverride: stopTimeout, diagnostics: null, foregroundTrigger: trigger, retryDelay: retry, webAuthorizationSource: web);
        coordinator.Start();

        return new Rig
        {
            Coordinator = coordinator, Transport = transport, Capture = capture, Processor = processor, Writes = writes, Trigger = trigger,
            Gate = gate, RetryDelay = retry, Lifecycle = lifecycle, FakeLifecycle = fake, Web = web,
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
    public void R8a_TheAuthorizationInputs_CarryNoWindowHandle()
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

        Assert.True(stop.Wait(WaitTimeout), "Stop() must complete");
        Assert.Equal(2, rig.Capture.Calls);                                                  // no re-capture after shutdown began
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
    }
}
