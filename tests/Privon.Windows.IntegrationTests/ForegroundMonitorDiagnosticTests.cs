using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

// 041-JP-TRIGGER-03 (non-release diagnostic). The Windows-layer observations of the foreground-change path: hook-callback counters,
// signal dequeue/delivery, the signal id a subscriber can read, and the capture failure step. OS-free (FakeForegroundChangeNative /
// FakeForegroundTargetSource): no real hook, window or process is touched.
public class ForegroundMonitorDiagnosticTests
{
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    private sealed class Collector
    {
        private readonly object _gate = new();
        private readonly List<ForegroundMonitorDiagnosticEvent> _events = [];

        public void Add(ForegroundMonitorDiagnosticEvent e)
        {
            lock (_gate) _events.Add(e);
        }

        public IReadOnlyList<ForegroundMonitorDiagnosticEvent> Events
        {
            get
            {
                lock (_gate) return _events.ToArray();
            }
        }
    }

    // A native layer that does NOT implement the optional counter companion (every pre-existing implementation looks like this).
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

    // ---------------------------------------------------------------- diagnostics OFF: nothing changes

    [Fact]
    public async Task NoSubscriber_CountersAreNeverEnabled_AndNoSignalIdIsAssigned()
    {
        var native = new FakeForegroundChangeNative();
        var monitor = new ForegroundChangeMonitor(native);
        long idSeenBySubscriber = -1;
        int raised = 0;
        monitor.ForegroundChanged += (_, _) =>
        {
            idSeenBySubscriber = monitor.CurrentSignalId;
            Interlocked.Increment(ref raised);
        };

        monitor.Start();
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => Volatile.Read(ref raised) == 1);
        monitor.Stop();

        Assert.Equal(0, native.EnableCountersCalls);
        Assert.Equal(0, idSeenBySubscriber);
        Assert.Equal(0, monitor.CurrentSignalId);
        // the lifecycle call sequence is exactly the pre-existing one
        Assert.Equal(
            [
                nameof(FakeForegroundChangeNative.RegisterWindowClass),
                nameof(FakeForegroundChangeNative.CreateMessageOnlyWindow),
                nameof(FakeForegroundChangeNative.SetHook),
                nameof(FakeForegroundChangeNative.Unhook),
                nameof(FakeForegroundChangeNative.DestroyWindow),
                nameof(FakeForegroundChangeNative.UnregisterWindowClass),
            ],
            native.CallLog);
    }

    // ---------------------------------------------------------------- diagnostics ON

    [Fact]
    public async Task Subscriber_EnablesCountersBeforeTheHook_AndReportsMonitorStarted()
    {
        var native = new FakeForegroundChangeNative();
        var monitor = new ForegroundChangeMonitor(native);
        var collected = new Collector();
        monitor.DiagnosticObserved += (_, e) => collected.Add(e);

        monitor.Start();
        await WaitUntilAsync(() => collected.Events.Count >= 1);
        monitor.Stop();

        Assert.Equal(1, native.EnableCountersCalls);
        Assert.True(native.EnabledBeforeSetHook);
        var started = Assert.Single(collected.Events);
        Assert.Equal(ForegroundMonitorDiagnosticKind.MonitorStarted, started.Kind);
        Assert.Equal(0, started.SignalId);
    }

    [Fact]
    public async Task Signal_IsDequeuedThenDelivered_WithOneIdThatTheSubscriberCanRead_AndTheHookCountersAreReported()
    {
        var native = new FakeForegroundChangeNative
        {
            CountersToReport = new ForegroundHookCounters(
                CallbacksObserved: 7, CallbacksAccepted: 6, PostFailures: 1, LastHwnd: 0x1234, LastEventTimeMs: 99, LastCallbackTicks: 5),
        };
        var monitor = new ForegroundChangeMonitor(native);
        var collected = new Collector();
        monitor.DiagnosticObserved += (_, e) => collected.Add(e);
        var idsSeenBySubscriber = new ConcurrentQueue<long>();
        monitor.ForegroundChanged += (_, _) => idsSeenBySubscriber.Enqueue(monitor.CurrentSignalId);

        monitor.Start();
        native.RaiseForegroundChanged();
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => collected.Events.Count(e => e.Kind == ForegroundMonitorDiagnosticKind.SignalDelivered) == 2);
        monitor.Stop();

        var events = collected.Events;
        Assert.Equal(
            [
                ForegroundMonitorDiagnosticKind.MonitorStarted,
                ForegroundMonitorDiagnosticKind.SignalDequeued, ForegroundMonitorDiagnosticKind.SignalDelivered,
                ForegroundMonitorDiagnosticKind.SignalDequeued, ForegroundMonitorDiagnosticKind.SignalDelivered,
            ],
            events.Select(e => e.Kind).ToArray());
        Assert.Equal([0L, 1L, 1L, 2L, 2L], events.Select(e => e.SignalId).ToArray());
        Assert.Equal([1L, 2L], idsSeenBySubscriber.ToArray());                       // the subscriber saw the id of the signal it was handling

        var dequeued = events[1];
        Assert.Equal(7, dequeued.HookCallbacksObserved);
        Assert.Equal(6, dequeued.HookCallbacksAccepted);
        Assert.Equal(1, dequeued.HookPostFailures);
        Assert.Equal(0x1234, dequeued.LastHookHwnd);
        Assert.Equal(99u, dequeued.LastHookEventTimeMs);
        Assert.False(events[2].SubscriberFaulted);

        for (int i = 1; i < events.Count; i++)
            Assert.True(events[i].MonotonicTicks >= events[i - 1].MonotonicTicks, "monotonic ticks must not go backwards");
    }

    [Fact]
    public async Task ThrowingForegroundSubscriber_IsReportedAsFaulted_AndTheMonitorKeepsDelivering()
    {
        var native = new FakeForegroundChangeNative();
        var monitor = new ForegroundChangeMonitor(native);
        var collected = new Collector();
        monitor.DiagnosticObserved += (_, e) => collected.Add(e);
        int calls = 0;
        monitor.ForegroundChanged += (_, _) =>
        {
            if (Interlocked.Increment(ref calls) == 1) throw new InvalidOperationException("synthetic subscriber failure");
        };

        monitor.Start();
        native.RaiseForegroundChanged();
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => collected.Events.Count(e => e.Kind == ForegroundMonitorDiagnosticKind.SignalDelivered) == 2);
        monitor.Stop();

        var delivered = collected.Events.Where(e => e.Kind == ForegroundMonitorDiagnosticKind.SignalDelivered).ToArray();
        Assert.True(delivered[0].SubscriberFaulted);
        Assert.False(delivered[1].SubscriberFaulted);
        Assert.Equal(2, Volatile.Read(ref calls));
    }

    [Fact]
    public async Task ThrowingDiagnosticSubscriber_NeverBreaksDeliveryOrTheMessageLoop()
    {
        var native = new FakeForegroundChangeNative();
        var monitor = new ForegroundChangeMonitor(native);
        monitor.DiagnosticObserved += (_, _) => throw new InvalidOperationException("synthetic diagnostic failure");
        int raised = 0;
        monitor.ForegroundChanged += (_, _) => Interlocked.Increment(ref raised);

        monitor.Start();
        native.RaiseForegroundChanged();
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => Volatile.Read(ref raised) == 2);
        monitor.Stop();
    }

    [Fact]
    public async Task NativeWithoutTheCounterCompanion_StillReportsSignals_WithZeroCounters()
    {
        var native = new PlainNative();
        var monitor = new ForegroundChangeMonitor(native);
        var collected = new Collector();
        monitor.DiagnosticObserved += (_, e) => collected.Add(e);

        monitor.Start();
        native.Raise();
        await WaitUntilAsync(() => collected.Events.Any(e => e.Kind == ForegroundMonitorDiagnosticKind.SignalDelivered));
        monitor.Stop();

        var dequeued = collected.Events.Single(e => e.Kind == ForegroundMonitorDiagnosticKind.SignalDequeued);
        Assert.Equal(0, dequeued.HookCallbacksObserved);
        Assert.Equal(0, dequeued.LastHookHwnd);
    }

    [Fact]
    public async Task EventText_IsOnlyNamesAndNumbers()
    {
        var native = new FakeForegroundChangeNative
        {
            CountersToReport = new ForegroundHookCounters(3, 3, 0, 0xABCDEF, 12345, 777),
        };
        var monitor = new ForegroundChangeMonitor(native);
        var collected = new Collector();
        monitor.DiagnosticObserved += (_, e) => collected.Add(e);

        monitor.Start();
        native.RaiseForegroundChanged();
        await WaitUntilAsync(() => collected.Events.Any(e => e.Kind == ForegroundMonitorDiagnosticKind.SignalDelivered));
        monitor.Stop();

        var shape = new Regex(@"^[A-Za-z]+=-?[A-Za-z0-9]+(\|[A-Za-z]+=-?[A-Za-z0-9]+)*$");
        Assert.All(collected.Events, e => Assert.Matches(shape, e.ToString()));
    }

    [Fact]
    public void EventType_HasNoTextProperty()
    {
        Assert.DoesNotContain(
            typeof(ForegroundMonitorDiagnosticEvent).GetProperties(),
            p => p.PropertyType == typeof(string) || p.PropertyType == typeof(object));
    }

    // ---------------------------------------------------------------- the real native layer's counters (no real hook is installed)

    [Fact]
    public void Win32Native_CountsAcceptedRejectedAndFailedPosts_WithInterlockedNumbersOnly()
    {
        var native = new Win32ForegroundChangeNative();
        Assert.Equal(default, native.ReadCounters());

        native.ObserveCallback(accepted: true, posted: true, hwnd: 100, eventTimeMs: 5);
        native.ObserveCallback(accepted: false, posted: false, hwnd: 0, eventTimeMs: 6);
        native.ObserveCallback(accepted: true, posted: false, hwnd: 200, eventTimeMs: 7);

        var c = native.ReadCounters();
        Assert.Equal(3, c.CallbacksObserved);
        Assert.Equal(2, c.CallbacksAccepted);
        Assert.Equal(1, c.PostFailures);
        Assert.Equal(200, c.LastHwnd);
        Assert.Equal(7u, c.LastEventTimeMs);
        Assert.True(c.LastCallbackTicks > 0);
    }

    [Fact]
    public void Win32Native_AcceptanceRuleIsUnchanged()
    {
        Assert.True(Win32ForegroundChangeNative.IsAcceptableForegroundEvent(0x0003, 5));
        Assert.False(Win32ForegroundChangeNative.IsAcceptableForegroundEvent(0x0003, 0));
        Assert.False(Win32ForegroundChangeNative.IsAcceptableForegroundEvent(0x0004, 5));
    }

    // ---------------------------------------------------------------- capture failure step

    [Fact]
    public void Capture_ReportsWhichStepFailed_AndTheResultEqualsTheTwoArgumentOverload()
    {
        var ok = new FakeForegroundTargetSource();
        Assert.True(ForegroundIdentityCapture.TryCapture(ok, out var snapshot, out var step));
        Assert.Equal(ForegroundCaptureFailureStep.None, step);
        Assert.True(snapshot.IsResolved);

        var noWindow = new FakeForegroundTargetSource { ForegroundWindowResult = 0 };
        Assert.False(ForegroundIdentityCapture.TryCapture(noWindow, out _, out step));
        Assert.Equal(ForegroundCaptureFailureStep.NoForegroundWindow, step);
        Assert.False(ForegroundIdentityCapture.TryCapture(new FakeForegroundTargetSource { ForegroundWindowResult = 0 }, out _));

        var noPid = new FakeForegroundTargetSource { WindowThreadProcessIdResult = false };
        Assert.False(ForegroundIdentityCapture.TryCapture(noPid, out _, out step));
        Assert.Equal(ForegroundCaptureFailureStep.NoProcessId, step);

        var unconfirmed = new FakeForegroundTargetSource { ProcessNameResult = false };
        Assert.False(ForegroundIdentityCapture.TryCapture(unconfirmed, out _, out step));
        Assert.Equal(ForegroundCaptureFailureStep.IdentityNotConfirmed, step);

        var moved = new FakeForegroundTargetSource { ConfirmationForegroundProcessIdOverride = 9999 };
        Assert.False(ForegroundIdentityCapture.TryCapture(moved, out _, out step));
        Assert.Equal(ForegroundCaptureFailureStep.IdentityNotConfirmed, step);
    }

    [Fact]
    public void Inspector_CaptureWithStep_ReturnsTheSameSnapshotAsCapture()
    {
        var inspector = new ForegroundTargetInspector(new FakeForegroundTargetSource());
        var plain = inspector.Capture();
        var withStep = inspector.Capture(out var step);
        Assert.Equal(plain, withStep);
        Assert.Equal(ForegroundCaptureFailureStep.None, step);

        var failing = new ForegroundTargetInspector(new FakeForegroundTargetSource { ForegroundWindowResult = 0 });
        Assert.False(failing.Capture(out step).IsResolved);
        Assert.Equal(ForegroundCaptureFailureStep.NoForegroundWindow, step);
    }
}
