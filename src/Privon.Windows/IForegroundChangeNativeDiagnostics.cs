namespace Privon.Windows;

/// <summary>
/// 041-JP-TRIGGER-03 (non-release diagnostic) -- the hook-callback counters a native layer may keep for
/// <see cref="ForegroundChangeMonitor"/>'s diagnostic events. Plain numbers, written from the WinEvent callback with
/// interlocked operations only (no I/O, no allocation, no waiting).
/// </summary>
internal readonly record struct ForegroundHookCounters(
    long CallbacksObserved,
    long CallbacksAccepted,
    long PostFailures,
    long LastHwnd,
    uint LastEventTimeMs,
    long LastCallbackTicks);

/// <summary>
/// OPTIONAL companion of <see cref="IForegroundChangeNative"/> (a native layer that does not implement it simply reports
/// no hook counters; every existing implementation and test double is unaffected). <see cref="EnableCounters"/> is called by the
/// monitor on its owner thread BEFORE the hook is installed, and only when somebody subscribed to
/// <see cref="ForegroundChangeMonitor.DiagnosticObserved"/> -- so with diagnostics OFF the callback does exactly what it did before.
/// </summary>
internal interface IForegroundChangeNativeDiagnostics
{
    void EnableCounters();

    ForegroundHookCounters ReadCounters();
}
