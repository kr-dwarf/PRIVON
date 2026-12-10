using System.Diagnostics;

namespace Privon.Windows;

/// <summary>
/// 041-JP-TRIGGER-03 (non-release diagnostic) -- what a <see cref="ForegroundChangeMonitor.DiagnosticObserved"/> observation is about.
/// Declared with <see cref="None"/> first so <c>default</c> is never mistaken for a real observation.
/// </summary>
public enum ForegroundMonitorDiagnosticKind
{
    None = 0,

    /// <summary>The WinEvent hook was installed successfully on the owner thread (counters were enabled before it).</summary>
    MonitorStarted,

    /// <summary>The owner thread retrieved a "foreground changed" message the hook callback had posted, and is about to raise
    /// <see cref="ForegroundChangeMonitor.ForegroundChanged"/>. The hook counters describe the callbacks seen so far.</summary>
    SignalDequeued,

    /// <summary>Every <see cref="ForegroundChangeMonitor.ForegroundChanged"/> subscriber has returned (or one of them threw:
    /// <see cref="ForegroundMonitorDiagnosticEvent.SubscriberFaulted"/>).</summary>
    SignalDelivered,
}

/// <summary>
/// 041-JP-TRIGGER-03 (non-release diagnostic) -- one metadata-only observation of the foreground-change path inside
/// <see cref="ForegroundChangeMonitor"/>. Numbers and flags only: no process name, no window title, no text of any kind.
/// <see cref="LastHookHwnd"/> is the raw window handle value the OS reported for the most recent hook callback (a number, not
/// a title or a path).
///
/// Raised on the monitor's own owner thread, NEVER inside the WinEvent callback itself (the callback only increments
/// counters). <see cref="SignalId"/> is the same value <see cref="ForegroundChangeMonitor.CurrentSignalId"/> reports to a
/// subscriber of <see cref="ForegroundChangeMonitor.ForegroundChanged"/> while that signal is being delivered, which is what
/// lets a downstream layer attach the same id to its own observation. 0 means "not a signal" (e.g. <see cref="ForegroundMonitorDiagnosticKind.MonitorStarted"/>).
/// </summary>
public readonly record struct ForegroundMonitorDiagnosticEvent(
    long SignalId,
    ForegroundMonitorDiagnosticKind Kind,
    long MonotonicTicks,
    long HookCallbacksObserved,
    long HookCallbacksAccepted,
    long HookPostFailures,
    long LastHookHwnd,
    uint LastHookEventTimeMs,
    long LastHookCallbackTicks,
    bool SubscriberFaulted)
{
    public override string ToString() =>
        $"monoUs={ToMicroseconds(MonotonicTicks)}|signal={SignalId}|kind={Kind}|hookObserved={HookCallbacksObserved}|hookAccepted={HookCallbacksAccepted}" +
        $"|hookPostFailed={HookPostFailures}|lastHookHwnd={LastHookHwnd}|lastHookEventMs={LastHookEventTimeMs}|lastHookMonoUs={ToMicroseconds(LastHookCallbackTicks)}" +
        $"|subscriberFaulted={SubscriberFaulted}";

    internal static long ToMicroseconds(long ticks) => ticks == 0 ? 0 : (long)(ticks * 1_000_000.0 / Stopwatch.Frequency);
}
