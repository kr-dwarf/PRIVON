using Privon.Windows;

namespace Privon.App;

// 041-JP-TRIGGER-08. Two narrow, OPTIONAL seams that let the coordinator ask a verifiable question about a foreground signal: "which window did the hook announce, and is
// the process that owns it a SUPPORTED target?". The answer is a HINT used only to decide whether a short, count-bounded re-capture is worth making. It is never an
// approval: whatever the hint says, the target is authorized only by a FRESH capture and the unchanged TargetGate, and the clipboard is read only for that capture.
// A trigger or a capture without these seams simply gets no hint, and a foreground signal without a hint behaves exactly as it did before.

/// <summary>
/// OPTIONAL companion of <see cref="IClipboardForegroundTrigger"/>: the window handle the foreground hook announced for the signal that is being delivered right now
/// (0 = unknown). Read synchronously inside the coordinator's own signal handler, so it belongs to THAT signal; the coordinator stores it in the work item and never
/// re-reads it later. A number, never an identity: it is meaningless until <see cref="IForegroundWindowOwnerResolver"/> resolves who owns it.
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
