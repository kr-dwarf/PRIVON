namespace Privon.Windows;

/// <summary>
/// 041-JP-TRIGGER-08 / -10. The window handle the foreground hook most recently ANNOUNCED (0 = none yet). Kept by the native layer with one interlocked write in the hook
/// callback (no I/O, no allocation, no waiting) and handed out by <see cref="ForegroundChangeMonitor.LastAnnouncedWindow"/> when a signal is delivered. It is the LATEST
/// accepted announcement, overwritten by every later one: it is not tied to the announcement that raised a particular signal (see the monitor's ANNOUNCED_WINDOW_HINT
/// terms). A number only: it says nothing about who owns the window and is never an authorization. OPTIONAL companion of <see cref="IForegroundChangeNative"/>: a native
/// layer without it simply announces no window.
/// </summary>
internal interface IForegroundChangeNativeAnnouncement
{
    long LastAnnouncedWindow { get; }
}

/// <summary>
/// 041-JP-TRIGGER-08. OPTIONAL companion of <see cref="IForegroundTargetSource"/>: the mechanical identity of the process that OWNS a window, resolved without the
/// "is that process the foreground right now" confirmation that <see cref="IForegroundTargetSource.TryResolveConfirmedForegroundIdentity"/> performs (that confirmation
/// is exactly what lags behind the hook). The snapshot is resolved, carries the process name and package identity, and NEVER signature evidence (a hint is never worth
/// an Authenticode verification). It is used only as a hint; authorization needs a confirmed capture.
/// </summary>
internal interface IForegroundOwnerSource
{
    bool TryResolveWindowOwnerIdentity(nint hwnd, out ForegroundTargetSnapshot snapshot);
}
