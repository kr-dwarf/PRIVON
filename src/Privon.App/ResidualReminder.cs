using Privon.Windows;

namespace Privon.App;

internal enum ReminderKind
{
    /// <summary>A copy PRIVON checked in front of a supported AI app is still on the clipboard with the original text.</summary>
    OriginalRemains,
    /// <summary>A copy made outside AI apps holds personal information (only when the user asked for that check).</summary>
    CopiedOutsideAiApps,
}

internal sealed class ResidualReminder : IClipboardDiagnosticRecorder, IDisposable
{
    public ResidualReminder(
        Func<LifetimeSettings> settings, Func<uint> currentSequence, Func<uint, Task<bool>> holdsPersonalInformation, Func<bool> isPaused,
        IClipboardDiagnosticRecorder? inner = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
    }

    public event EventHandler<ReminderKind>? Due;

    public void OnCopy(ClipboardChangeNotification notification) => throw new NotImplementedException();
    public void Record(ClipboardDiagnosticEvent diagnosticEvent) => throw new NotImplementedException();
    public void Cancel() => throw new NotImplementedException();
    public void Dispose() { Due = null; }
}
