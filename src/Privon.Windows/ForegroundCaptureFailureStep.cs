namespace Privon.Windows;

/// <summary>
/// 041-JP-TRIGGER-03 (non-release diagnostic) -- which step of the coherent foreground-identity capture produced an unresolved
/// snapshot. A plain enum: it carries no identity, path, title or error text. <see cref="None"/> first so <c>default</c> never reads as a failure.
/// </summary>
public enum ForegroundCaptureFailureStep
{
    None = 0,

    /// <summary><c>GetForegroundWindow</c> returned no window (a transition between windows, or none).</summary>
    NoForegroundWindow,

    /// <summary>The foreground window has no usable process id.</summary>
    NoProcessId,

    /// <summary>The single-handle identity resolution failed (the process could not be opened or named, or the foreground moved to a
    /// different process while it was being resolved).</summary>
    IdentityNotConfirmed,
}
