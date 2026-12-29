using Privon.App;
using Privon.Core;
using Privon.Windows;

namespace Privon.App.Tests;

// PRE06 (co4) -- the limits of asking the web source again (WebFirstCopyRedTests shows why it is asked again). Only for the same copy, only while the same
// process is in front and PRIVON runs unpaused, a counted number of times, and never a way past the ordinary guarded read.
public class WebAskAgainGuardTests
{
    private const uint BrowserPid = 5100;
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    private static readonly ForegroundTargetSnapshot Chrome = new(IsResolved: true, ProcessId: BrowserPid, ProcessName: "chrome",
        PackageIdentity: PackageIdentityResolution.NoPackage, PackageFamilyName: null,
        ExecutableSignature: ExecutableSignatureResolution.Trusted, SignerOrganization: "Google LLC");

    private static readonly ForegroundTargetSnapshot Notepad = new(IsResolved: true, ProcessId: 11664, ProcessName: "Notepad",
        PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: null,
        ExecutableSignature: ExecutableSignatureResolution.Trusted, SignerOrganization: "Microsoft Corporation");

    private enum Answer { NotYet, No, Yes }

    [Fact]
    public async Task ANewerCopyDuringThePause_EndsTheAsking_ForTheOlderOne()
    {
        var rig = Rig.Create(blockDelays: true, Answer.NotYet, Answer.No);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync(untilDelayed: true);

        rig.Transport.RaiseChanged(Copy(297));
        rig.ReleaseDelays();
        await WaitAsync(() => rig.Web.BrowserQuestions == 2);   // one for each copy
        await rig.QuiesceAsync();
        rig.Coordinator.Stop();

        Assert.Equal(2, rig.Web.BrowserQuestions);
        Assert.Equal(1, rig.Delays.CallCount);
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    [Fact]
    public async Task AnotherAppInFrontAfterThePause_EndsTheAsking()
    {
        var rig = Rig.Create(blockDelays: true, Answer.NotYet, Answer.Yes);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync(untilDelayed: true);

        rig.Window.Current = Notepad;
        rig.ReleaseDelays();
        await rig.QuiesceAsync();
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Web.BrowserQuestions);
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    [Fact]
    public async Task APauseByTheUser_EndsTheAsking()
    {
        var rig = Rig.Create(blockDelays: true, Answer.NotYet, Answer.Yes);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync(untilDelayed: true);

        rig.Paused = true;
        rig.ReleaseDelays();
        await rig.QuiesceAsync();
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Web.BrowserQuestions);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    [Fact]
    public async Task Stopping_EndsTheAsking()
    {
        var rig = Rig.Create(blockDelays: true, Answer.NotYet, Answer.Yes);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync(untilDelayed: true);

        var stop = Task.Run(rig.Coordinator.Stop);
        await WaitAsync(() => rig.Trigger.Stopped);
        rig.ReleaseDelays();
        await stop.WaitAsync(WaitTimeout);

        Assert.Equal(1, rig.Web.BrowserQuestions);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    // Whatever is waiting behind this item (another switch here) runs at once instead of after the pauses.
    [Fact]
    public async Task AnotherSignalWaiting_EndsTheAsking_SoThatItRunsAtOnce()
    {
        var rig = Rig.Create(blockDelays: true, Answer.NotYet, Answer.Yes);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync(untilDelayed: true);

        rig.Trigger.Raise();
        rig.ReleaseDelays();
        await WaitAsync(() => rig.Writes.CallCount == 1);
        await rig.QuiesceAsync();
        rig.Coordinator.Stop();

        Assert.Equal(2, rig.Web.BrowserQuestions);   // the refused one and the waiting item's own
        Assert.Equal(1, rig.Delays.CallCount);
    }

    [Fact]
    public async Task ACopyAlreadyProtected_IsNotAskedAboutAgain()
    {
        var rig = Rig.Create(blockDelays: false, Answer.Yes, Answer.NotYet);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync();

        await rig.BringBrowserAsync();
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Writes.CallCount);
        Assert.Equal(2, rig.Web.BrowserQuestions);
        Assert.Equal(0, rig.Delays.CallCount);
    }

    [Fact]
    public async Task APlainRefusal_IsNotAskedAgain()
    {
        var rig = Rig.Create(blockDelays: false, Answer.No, Answer.Yes);
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserAsync();
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Web.BrowserQuestions);
        Assert.Equal(0, rig.Delays.CallCount);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    // The clipboard must still be the one announced for that copy: a change whose own notification has not arrived is not processed.
    [Fact]
    public async Task AfterAskingAgain_AnotherClipboardSequence_IsNotProcessed()
    {
        var rig = Rig.Create(blockDelays: false, Answer.NotYet, Answer.Yes);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(999, true, "synthetic clipboard text"));
        await rig.CopyElsewhereAsync();

        await rig.BringBrowserAsync();
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Processor.CallCount);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    // "The same copy" can only be shown by its clipboard sequence. Without one -- an announcement that carried none, or content that was never announced --
    // nothing is asked again, exactly as the other re-evaluation of the foreground does.
    [Theory]
    [InlineData(true)]    // announced, without a reliable sequence
    [InlineData(false)]   // on the clipboard before any announcement
    public async Task ACopyWithoutAKnownSequence_IsNotAskedAboutAgain(bool announced)
    {
        var rig = Rig.Create(blockDelays: false, Answer.NotYet, Answer.Yes);
        if (announced)
        {
            rig.Transport.RaiseChanged(new ClipboardChangeNotification(0, HasReliableSequence: false, HasUnicodeText: true));
            await WaitAsync(() => rig.Window.Captures >= 1);
            await rig.QuiesceAsync();
        }

        await rig.BringBrowserAsync();
        rig.Coordinator.Stop();

        Assert.Equal(1, rig.Web.BrowserQuestions);
        Assert.Equal(0, rig.Delays.CallCount);
        Assert.Equal(0, rig.Transport.ReadCallCount);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    [Fact]
    public async Task ACopyMadeInsideTheBrowser_IsAskedAgainTheSameWay()
    {
        var rig = Rig.Create(blockDelays: false, Answer.NotYet, Answer.Yes);
        rig.Window.Current = Chrome;

        rig.Transport.RaiseChanged(Copy(296));
        await WaitAsync(() => rig.Writes.CallCount == 1);
        await rig.QuiesceAsync();
        rig.Coordinator.Stop();

        Assert.Equal(2, rig.Web.BrowserQuestions);
        Assert.Equal(100, rig.Delays.RequestedDurations.Sum(d => (int)d.TotalMilliseconds));
    }

    // A write retried because the clipboard was busy asks for a new decision each time; that one may be a moment early too.
    [Fact]
    public async Task ARetriedWrite_AsksAgain_WhenItsNewDecisionWasAMomentEarly()
    {
        var rig = Rig.Create(blockDelays: false, Answer.Yes, Answer.NotYet, Answer.Yes);
        rig.Writes.ScriptWriteResults(ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: false), ClipboardWriteResult.Success(7));
        await rig.CopyElsewhereAsync();

        await rig.BringBrowserAsync();
        rig.Coordinator.Stop();

        Assert.Equal(2, rig.Writes.CallCount);
        Assert.Equal(3, rig.Web.BrowserQuestions);
    }

    private static ClipboardChangeNotification Copy(uint sequence) => new(sequence, HasReliableSequence: true, HasUnicodeText: true);

    private static async Task WaitAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + WaitTimeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition was not met within the timeout.");
            await Task.Delay(10);
        }
    }

    private sealed class Rig
    {
        public required ClipboardPrivacyCoordinator Coordinator { get; set; }
        public required FakeClipboardReadTransport Transport { get; init; }
        public required FakeClipboardWriteTransport Writes { get; init; }
        public required FakeClipboardPrivacyProcessor Processor { get; init; }
        public required FakeClipboardRetryDelay Delays { get; init; }
        public required ClipboardOperationGate Gate { get; init; }
        public required Front Window { get; init; }
        public required Signal Trigger { get; init; }
        public required ScriptedWeb Web { get; init; }
        public volatile bool Paused;

        public static Rig Create(bool blockDelays, params Answer[] answers)
        {
            var transport = new FakeClipboardReadTransport
            {
                NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(296, true, "synthetic clipboard text")),
            };
            var processor = new FakeClipboardPrivacyProcessor
            {
                ResultToReturn = new ClipboardPrivacyProcessingResult(1, 0, 1, 0, 0),
                WritePlanToReturn = new ClipboardWritePlan("protected replacement"),
            };
            var writes = new FakeClipboardWriteTransport { NextResult = ClipboardWriteResult.Success(7) };
            var delays = new FakeClipboardRetryDelay { BlockUntilReleased = blockDelays };
            var gate = new ClipboardOperationGate();
            var window = new Front { Current = Notepad };
            var trigger = new Signal();
            var web = new ScriptedWeb(answers);
            var lifecycle = new ClipboardDecisionScopeLifecycle();
            var rig = new Rig
            {
                Coordinator = null!, Transport = transport, Writes = writes, Processor = processor, Delays = delays, Gate = gate, Window = window,
                Trigger = trigger, Web = web,
            };
            rig.Coordinator = new ClipboardPrivacyCoordinator(
                transport, window, processor, writes, lifecycle, new ClipboardDecisionSessionPublisher(lifecycle), gate,
                new FakeClipboardComposerVerificationHandoff(), new FakeClipboardComposerVerificationInvalidation(),
                stopTimeoutOverride: null, diagnostics: new FakeClipboardDiagnosticRecorder(), foregroundTrigger: trigger, retryDelay: delays,
                webAuthorizationSource: web, isPaused: () => rig.Paused);
            rig.Coordinator.Start();
            return rig;
        }

        public void ReleaseDelays()
        {
            Delays.BlockUntilReleased = false;
            Delays.ReleaseAll();
        }

        public async Task CopyElsewhereAsync()
        {
            Transport.RaiseChanged(Copy(296));
            await WaitAsync(() => Window.Captures >= 1);
            await QuiesceAsync();
        }

        public async Task BringBrowserAsync(bool untilDelayed = false)
        {
            int before = Window.Captures;
            Window.Current = Chrome;
            Trigger.Raise();
            await WaitAsync(() => Window.Captures > before);
            if (untilDelayed)
                Assert.True(Delays.WaitUntilEntered(WaitTimeout), "The pause before asking again was never entered.");
            else
                await QuiesceAsync();
        }

        public async Task QuiesceAsync()
        {
            await Gate.WaitAsync();
            Gate.Release();
        }
    }

    private sealed class Front : IForegroundTargetCapture
    {
        private int _captures;
        private readonly object _gate = new();
        private ForegroundTargetSnapshot _current;

        public ForegroundTargetSnapshot Current
        {
            get { lock (_gate) return _current; }
            set { lock (_gate) _current = value; }
        }

        public int Captures => Volatile.Read(ref _captures);

        public ForegroundTargetSnapshot Capture()
        {
            Interlocked.Increment(ref _captures);
            return Current;
        }
    }

    private sealed class Signal : IClipboardForegroundTrigger
    {
        public event EventHandler? Changed;
        public volatile bool Stopped;

        public void Start() { }

        public void Stop() => Stopped = true;

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
    }

    // Answers only about the browser; another app is declined outright, as the real source does without a session. The last answer repeats.
    private sealed class ScriptedWeb(Answer[] answers) : IWebClipboardAuthorizationSource, IWebClipboardAuthorizationAttemptSource
    {
        private int _asked;

        public int BrowserQuestions => Volatile.Read(ref _asked);

        public async Task<WebClipboardAuthorization?> AuthorizeAsync(ForegroundTargetSnapshot foreground) => (await AttemptAsync(foreground)).Authorization;

        public Task<WebClipboardAuthorizationAttempt> AttemptAsync(ForegroundTargetSnapshot foreground)
        {
            if (foreground.ProcessId != BrowserPid)
                return Task.FromResult(new WebClipboardAuthorizationAttempt(null, MayAskAgain: false));

            var answer = answers[Math.Min(Interlocked.Increment(ref _asked) - 1, answers.Length - 1)];
            return Task.FromResult(answer == Answer.Yes
                ? new WebClipboardAuthorizationAttempt(new WebClipboardAuthorization(SupportedWebTarget.ClaudeWeb, new Current()), MayAskAgain: false)
                : new WebClipboardAuthorizationAttempt(null, MayAskAgain: answer == Answer.NotYet));
        }

        private sealed class Current : IClipboardAuthorizationFreshness
        {
            public bool IsStillCurrent() => true;
        }
    }
}
