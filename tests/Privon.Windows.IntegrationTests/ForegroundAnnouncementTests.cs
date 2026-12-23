using System.Collections.Concurrent;
using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

// 041-JP-TRIGGER-08. The Windows-layer support for the foreground HINT: the window the hook announced for a signal, and the owner process of a window resolved without the
// foreground confirmation. OS-free except for two read-only lookups of THIS test process's own identity.
public class ForegroundAnnouncementTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    // A native layer WITHOUT the announcement companion (what every pre-TRIGGER-08 implementation looks like).
    private sealed class PlainNative : IForegroundChangeNative
    {
        private readonly BlockingCollection<ForegroundChangeMessageKind> _messages = new();
        public bool RegisterWindowClass(string className, out int win32Error) { win32Error = 0; return true; }
        public bool UnregisterWindowClass(string className, out int win32Error) { win32Error = 0; return true; }
        public bool CreateMessageOnlyWindow(string className, out nint hwnd, out int win32Error) { hwnd = 1; win32Error = 0; return true; }
        public bool DestroyWindow(nint hwnd, out int win32Error) { win32Error = 0; return true; }
        public bool SetHook(nint hwnd, out int win32Error) { win32Error = 0; return true; }
        public bool Unhook(out int win32Error) { win32Error = 0; return true; }
        public bool PostShutdown(nint hwnd) { _messages.Add(ForegroundChangeMessageKind.Shutdown); return true; }
        public ForegroundChangeMessageKind WaitForNextMessage(nint hwnd) => _messages.Take();
        public void Raise() => _messages.Add(ForegroundChangeMessageKind.Changed);
    }

    // A source that knows owners of a few windows -- and one that does not implement the optional owner seam at all (FakeForegroundTargetSource).
    private sealed class OwnerMapSource : IForegroundTargetSource, IForegroundOwnerSource
    {
        public nint GetForegroundWindow() => 0;
        public bool TryGetWindowThreadProcessId(nint hwnd, out uint processId) { processId = 0; return false; }

        public bool TryResolveConfirmedForegroundIdentity(
            uint expectedProcessId, out string? processName, out PackageIdentityResolution packageIdentity, out string? packageFamilyName,
            out ExecutableSignatureResolution executableSignature, out string? signerOrganization,
            out string? signedProductName)
        {
            signedProductName = null;
            processName = null; packageIdentity = default; packageFamilyName = null; executableSignature = default; signerOrganization = null;
            return false;
        }

        public bool TryResolveWindowOwnerIdentity(nint hwnd, out ForegroundTargetSnapshot snapshot)
        {
            if (hwnd == 131464)
            {
                snapshot = new ForegroundTargetSnapshot(true, 2716, "ChatGPT", PackageIdentityResolution.Resolved, "OpenAI.Codex_2p2nqsd0c76g0");
                return true;
            }

            snapshot = default;
            return false;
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

    // ---------------------------------------------------------------- the monitor hands the announced window to the subscriber of the (payload-free) event

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Monitor_ShowsTheAnnouncedWindow_OfTheSignalBeingDelivered_WithOrWithoutDiagnostics(bool withDiagnosticSubscriber)
    {
        var native = new FakeForegroundChangeNative();
        var monitor = new ForegroundChangeMonitor(native);
        if (withDiagnosticSubscriber)
            monitor.DiagnosticObserved += (_, _) => { };
        var seen = new ConcurrentQueue<long>();
        monitor.ForegroundChanged += (_, _) => seen.Enqueue(monitor.LastAnnouncedWindow);

        Assert.Equal(0, monitor.LastAnnouncedWindow);                       // nothing announced yet
        monitor.Start();
        native.AnnouncedWindowToReport = 131464;
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => seen.Count == 1);
        native.AnnouncedWindowToReport = 198320;
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => seen.Count == 2);
        monitor.Stop();

        Assert.Equal([131464L, 198320L], seen.ToArray());                   // each subscriber call saw ITS signal's window
    }

    [Fact]
    public async Task Monitor_WithANativeLayerThatAnnouncesNothing_ReportsZero_AndStillDeliversTheSignal()
    {
        var native = new PlainNative();
        var monitor = new ForegroundChangeMonitor(native);
        long seen = -1;
        monitor.ForegroundChanged += (_, _) => Interlocked.Exchange(ref seen, monitor.LastAnnouncedWindow);

        monitor.Start();
        native.Raise();
        await WaitUntilAsync(() => Interlocked.Read(ref seen) != -1);
        monitor.Stop();

        Assert.Equal(0, Interlocked.Read(ref seen));
    }

    [Fact]
    public void TheForegroundEvent_StaysThePayloadFreeEventHandler()
    {
        var eventInfo = typeof(ForegroundChangeMonitor).GetEvent(nameof(ForegroundChangeMonitor.ForegroundChanged));
        Assert.Equal(typeof(EventHandler), eventInfo!.EventHandlerType);
    }

    // ---------------------------------------------------------------- the real native layer remembers the accepted announcement, nothing else

    [Fact]
    public void Win32Native_RemembersOnlyAcceptedAnnouncements()
    {
        var native = new Win32ForegroundChangeNative();
        Assert.Equal(0, native.LastAnnouncedWindow);

        Assert.True(native.AcceptAnnouncement(0x0003, 131464));              // EVENT_SYSTEM_FOREGROUND with a window
        Assert.Equal(131464, native.LastAnnouncedWindow);

        Assert.False(native.AcceptAnnouncement(0x0004, 5));                  // another event type: rejected, not remembered
        Assert.False(native.AcceptAnnouncement(0x0003, 0));                  // no window: rejected, not remembered
        Assert.Equal(131464, native.LastAnnouncedWindow);

        Assert.True(native.AcceptAnnouncement(0x0003, 198320));
        Assert.Equal(198320, native.LastAnnouncedWindow);
    }

    // ---------------------------------------------------------------- owner identity of a window: a hint, resolved without foreground confirmation or signature evidence

    [Fact]
    public void Win32Source_ResolvesAProcessIdentityWithoutAnySignatureEvidence()
    {
        using var source = new Win32ForegroundTargetSource();

        Assert.True(source.TryResolveProcessIdentity((uint)Environment.ProcessId, out var own));

        Assert.True(own.IsResolved);
        Assert.Equal((uint)Environment.ProcessId, own.ProcessId);
        Assert.False(string.IsNullOrWhiteSpace(own.ProcessName));
        Assert.Equal(ExecutableSignatureResolution.NotInspected, own.ExecutableSignature);      // a hint is never worth an Authenticode verification
        Assert.Null(own.SignerOrganization);
    }

    [Fact]
    public void Win32Source_ReportsCannotTell_ForNoWindowNoProcessOrAProcessThatCannotBeOpened()
    {
        using var source = new Win32ForegroundTargetSource();

        Assert.False(source.TryResolveWindowOwnerIdentity(0, out var none));
        Assert.False(none.IsResolved);
        Assert.False(source.TryResolveProcessIdentity(0, out _));
        Assert.False(source.TryResolveProcessIdentity(0x7FFFFFF0u, out _));
    }

    [Fact]
    public void Inspector_ResolvesAWindowOwnerOnlyThroughTheOptionalSeam()
    {
        var withOwners = new ForegroundTargetInspector(new OwnerMapSource());
        var known = withOwners.ResolveWindowOwner(131464);
        Assert.True(known.IsResolved);
        Assert.Equal("ChatGPT", known.ProcessName);
        Assert.False(withOwners.ResolveWindowOwner(999).IsResolved);                           // unknown window: cannot tell

        var withoutOwners = new ForegroundTargetInspector(new FakeForegroundTargetSource());
        Assert.False(withoutOwners.ResolveWindowOwner(131464).IsResolved);                     // a source without the seam: cannot tell, never a guess
    }

    // The hint resolution never claims "foreground": it is NOT the confirmed capture, so a snapshot obtained that way is only ever a hint.
    [Fact]
    public void TheOwnerSeam_IsADifferentOperationFromTheConfirmedCapture()
    {
        var methods = typeof(IForegroundOwnerSource).GetMethods().Select(m => m.Name).ToArray();
        Assert.Equal([nameof(IForegroundOwnerSource.TryResolveWindowOwnerIdentity)], methods);
        Assert.DoesNotContain(
            typeof(IForegroundOwnerSource).GetMethods(),
            m => m.Name.Contains("Confirm", StringComparison.OrdinalIgnoreCase));
    }

    // ---------------------------------------------------------------- 041-JP-TRIGGER-10 I-2: consecutive announcements -- OBSERVED, NOT GUARANTEED
    // This records what happens when announcement B arrives before the signal of announcement A is dequeued. It documents a property of the hint (the NEWEST announcement
    // wins); it is NOT a promise that an event is tied to its own window. What the coordinator does with such signals is pinned in ForegroundSettleRedTests (I2a, I2b).
    [Fact]
    public async Task Monitor_WhenALaterAnnouncementArrivesBeforeAnEarlierSignalIsDequeued_TheEarlierSignalReadsTheLaterWindow()
    {
        var native = new FakeForegroundChangeNative();
        var monitor = new ForegroundChangeMonitor(native);
        var seen = new ConcurrentQueue<long>();
        using var firstEntered = new ManualResetEventSlim(false);
        using var releaseFirst = new ManualResetEventSlim(false);
        int calls = 0;
        monitor.ForegroundChanged += (_, _) =>
        {
            seen.Enqueue(monitor.LastAnnouncedWindow);
            if (Interlocked.Increment(ref calls) == 1)
            {
                firstEntered.Set();
                releaseFirst.Wait(WaitTimeout);                                   // hold the owner thread inside the first signal so the next two messages queue up
            }
        };

        monitor.Start();
        native.AnnouncedWindowToReport = 11;                                      // announcement X
        native.RaiseForegroundChanged();
        Assert.True(firstEntered.Wait(WaitTimeout));
        native.AnnouncedWindowToReport = 22;                                      // announcement A ... its signal is queued
        native.RaiseForegroundChanged();
        native.AnnouncedWindowToReport = 33;                                      // ... announcement B overwrites the value before A's signal is dequeued
        native.RaiseForegroundChanged();
        releaseFirst.Set();
        await WaitUntilAsync(() => seen.Count == 3);
        monitor.Stop();

        Assert.Equal([11L, 33L, 33L], seen.ToArray());                            // A's signal read B's window: no one-to-one linkage, and none is claimed
    }
}
