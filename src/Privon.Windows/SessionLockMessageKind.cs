namespace Privon.Windows;

/// <summary>
/// Classification of a message the owner thread's message loop retrieved -- deliberately just
/// enough to route the loop's own decisions (raise the lock notification, exit on shutdown, ignore
/// everything else). Mirrors <see cref="ClipboardMonitorMessageKind"/>'s own exact shape/precedent.
/// <see cref="Locked"/> covers every reason code that takes the session away from the user (0.6.0:
/// lock, console disconnect -- also a user switch --, remote disconnect, logoff); <see cref="Other"/>
/// covers the rest (unlock, logon, connect, ...).
/// </summary>
internal enum SessionLockMessageKind
{
    Locked,
    Shutdown,
    Other,
}
