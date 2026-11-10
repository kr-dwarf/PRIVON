using Privon.Windows;

namespace Privon.App;

// 041-JP-TRIGGER-08 / -10. Two narrow, OPTIONAL seams that let the coordinator ask a verifiable question when a foreground signal is handled: "which window did the hook
// LAST announce, and is the process that owns it a SUPPORTED target?". The answer is a HINT used only to decide whether a short, count-bounded re-capture is worth making.
// It is never an approval: whatever the hint says, the target is authorized only by a FRESH capture and the unchanged TargetGate, and the clipboard is read only for that
// capture. The hint is NOT tied to one particular announcement (see IForegroundSignalHint). A trigger or a capture without these seams simply gets no hint, and a
// foreground signal without a hint behaves exactly as it did before.

/// <summary>
/// OPTIONAL companion of <see cref="IClipboardForegroundTrigger"/> (041-JP-TRIGGER-10 amendment of the STEP56 contract; the event itself stays payload-free): the window
/// handle of the LATEST ACCEPTED foreground announcement as of the moment the coordinator's signal handler reads it (0 = none or unknown). A NON-AUTHORITATIVE HINT:
///   * it is the newest announcement, NOT a guaranteed record of which announcement raised the signal being handled. Announcements that arrive before an earlier signal is
///     dequeued overwrite one another, so a signal may carry the window of a LATER announcement; a one-to-one event-to-window correspondence is neither provided nor
///     to be assumed;
///   * the coordinator reads it once, inside its signal handler, stores it in the work item and never re-reads it later (so a later change cannot alter a queued item);
///   * it may be used ONLY to decide whether a fresh re-capture is worth making. It authorizes nothing: authorization is only a NEW target capture judged by the unchanged
///     TargetGate, and a wrong or stale hint can at worst cost a bounded number of extra captures;
///   * it is a number, never an identity: it is meaningless until <see cref="IForegroundWindowOwnerResolver"/> resolves who owns it.
/// </summary>
internal interface IForegroundSignalHint
{
    long AnnouncedWindow { get; }
}

/// <summary>
/// OPTIONAL companion of <see cref="IForegroundTargetCapture"/>: the mechanical identity of the process that owns a window, resolved WITHOUT the "is it the foreground
/// right now" confirmation (that confirmation is exactly what lags behind the hook). An unresolved snapshot (<c>default</c>) means "cannot tell" and is never treated as
/// anything but that. The result is shaped like a capture so that <see cref="TargetGate"/> can judge it, but it is only ever used as a hint.
/// </summary>
internal interface IForegroundWindowOwnerResolver
{
    ForegroundTargetSnapshot ResolveWindowOwner(long window);
}
