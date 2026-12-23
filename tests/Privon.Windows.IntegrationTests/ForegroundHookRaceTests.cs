using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

// 041-JP-TRIGGER-07 -- TEST-FIRST / RED ONLY (Windows layer).
//
// TRIGGER-05 recorded: the foreground hook announced a window of the ChatGPT process, but the foreground capture taken about 1 ms later still returned the
// previous window (Notepad); 25 ms later the foreground really was ChatGPT. This file reproduces that shape DETERMINISTICALLY with hand-written doubles --
// no real hook, window or process is touched -- and defines what the diagnostic event must be able to show about it.
public class ForegroundHookRaceTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    private const nint ChatGptWindow = 131464;      // the HWND the hook reported in TRIGGER-05
    private const nint NotepadWindow = 198320;
    private const uint ChatGptPid = 2716;
    private const uint NotepadPid = 11664;

    // A foreground source whose answer lags: the first `staleCalls` GetForegroundWindow calls still say Notepad, every later one says ChatGPT. A coherent
    // capture makes TWO such calls (the sample and the confirmation), so staleCalls = 2 makes exactly the first capture stale -- like the 1 ms capture.
    // It also maps ANY window handle to its owner process (what GetWindowThreadProcessId does), which the shared fake cannot do per handle.
    private sealed class LaggingForegroundSource(int staleCalls) : IForegroundTargetSource
    {
        private int _foregroundCalls;
        public int ForegroundCalls => Volatile.Read(ref _foregroundCalls);

        private static uint OwnerOf(nint hwnd) => hwnd == ChatGptWindow ? ChatGptPid : hwnd == NotepadWindow ? NotepadPid : 0;

        public nint GetForegroundWindow() => Interlocked.Increment(ref _foregroundCalls) <= staleCalls ? NotepadWindow : ChatGptWindow;

        public bool TryGetWindowThreadProcessId(nint hwnd, out uint processId)
        {
            processId = OwnerOf(hwnd);
            return processId != 0;
        }

        public bool TryResolveConfirmedForegroundIdentity(
            uint expectedProcessId, out string? processName, out PackageIdentityResolution packageIdentity, out string? packageFamilyName,
            out ExecutableSignatureResolution executableSignature, out string? signerOrganization,
            out string? signedProductName)
        {
            signedProductName = null;
            processName = null;
            packageIdentity = PackageIdentityResolution.Unresolved;
            packageFamilyName = null;
            executableSignature = ExecutableSignatureResolution.NotInspected;
            signerOrganization = null;

            if (expectedProcessId is not (ChatGptPid or NotepadPid)) return false;
            if (OwnerOf(GetForegroundWindow()) != expectedProcessId) return false;      // the foreground re-confirmation, as in production

            processName = expectedProcessId == ChatGptPid ? "ChatGPT" : "Notepad";
            packageIdentity = PackageIdentityResolution.Resolved;
            packageFamilyName = expectedProcessId == ChatGptPid ? "OpenAI.Codex_2p2nqsd0c76g0" : "Microsoft.WindowsNotepad_8wekyb3d8bbwe";
            return true;
        }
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

    // ============================================================================================================ W1a -- ALREADY_GREEN (characterization)
    // The race is reproducible without any OS: the signal's hook window belongs to ChatGPT, the capture taken inside the signal still says Notepad, and the next
    // capture says ChatGPT. This pins that a single early capture is NOT authoritative about "who became foreground" -- which is exactly why the future
    // re-evaluation must re-capture, and why the hook handle must never be used as the approval itself.
    [Fact]
    public async Task W1a_ASignalWhoseCaptureIsTooEarly_SeesTheOldWindow_WhileTheHookWindowBelongsToTheNewOne()
    {
        var native = new FakeForegroundChangeNative
        {
            CountersToReport = new ForegroundHookCounters(
                CallbacksObserved: 1, CallbacksAccepted: 1, PostFailures: 0, LastHwnd: ChatGptWindow, LastEventTimeMs: 1, LastCallbackTicks: 1),
        };
        var source = new LaggingForegroundSource(staleCalls: 2);
        var monitor = new ForegroundChangeMonitor(native);

        ForegroundTargetSnapshot atSignal = default;
        uint hookWindowOwner = 0;
        int done = 0;
        monitor.ForegroundChanged += (_, _) =>
        {
            atSignal = ForegroundIdentityCapture.TryCapture(source, out var snapshot) ? snapshot : default;     // what the coordinator does when the signal arrives
            source.TryGetWindowThreadProcessId((nint)native.ReadCounters().LastHwnd, out hookWindowOwner);
            Interlocked.Exchange(ref done, 1);
        };

        monitor.Start();
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => Volatile.Read(ref done) == 1);
        monitor.Stop();

        Assert.True(atSignal.IsResolved);
        Assert.Equal("Notepad", atSignal.ProcessName);                  // the early capture: still the old window ...
        Assert.Equal(ChatGptPid, hookWindowOwner);                       // ... while the hook window already belongs to ChatGPT: a mismatch
        Assert.NotEqual(atSignal.ProcessId, hookWindowOwner);

        // the very next capture agrees with the hook: the lag is transient
        Assert.True(ForegroundIdentityCapture.TryCapture(source, out var later));
        Assert.Equal("ChatGPT", later.ProcessName);
        Assert.Equal(hookWindowOwner, later.ProcessId);
    }

    // The same lag must never be turned into an approval by a recognized-but-wrong capture: the early capture is a perfectly coherent, resolved Notepad
    // identity -- there is no failure step to react to, only a wrong-looking-right answer. (Pins that "unresolved" handling is not the recovery trigger.)
    [Fact]
    public void W1a2_TheEarlyCapture_IsACoherentResolvedIdentity_NotAFailure()
    {
        var source = new LaggingForegroundSource(staleCalls: 2);

        Assert.True(ForegroundIdentityCapture.TryCapture(source, out var early, out var step));

        Assert.Equal(ForegroundCaptureFailureStep.None, step);
        Assert.True(early.IsResolved);
        Assert.Equal(NotepadPid, early.ProcessId);
    }

    // ============================================================================================================ W1b -- BLOCKED_BY_MISSING_API
    // Intended: the diagnostic event of ONE signal must let a reader see the mismatch without any other source -- i.e. ForegroundMonitorDiagnosticEvent should
    // carry, taken on the monitor's owner thread inside the same SignalDequeued observation:
    //   * the process id that owns the hook's window (hookHwndPid),
    //   * the foreground window and its process id at that moment (fgHwndAtSignal / fgPidAtSignal),
    // so that for the scenario above hookHwndPid == ChatGptPid and fgPidAtSignal == NotepadPid. Neither those properties nor a way to give the monitor a
    // foreground source for diagnostics exist today (the monitor has no IForegroundTargetSource, and no new P/Invoke may be added), so the test cannot be
    // written against the real API without inventing one. It is recorded here, not faked.
    [Fact(Skip = "BLOCKED_BY_MISSING_API: ForegroundMonitorDiagnosticEvent has no HookHwndProcessId / ForegroundWindowAtSignal / ForegroundProcessIdAtSignal, and ForegroundChangeMonitor has no diagnostic foreground source seam.")]
    public void W1b_TheSignalDiagnosticEvent_ShowsTheHookWindowOwnerAgainstTheForegroundAtTheSameInstant()
    {
    }
}
