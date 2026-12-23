using Privon.Windows;

namespace Privon.App;

/// <summary>0.5.0 (docs/restoration.md §6) -- the clipboard operations for copies that hold original values.</summary>
internal interface IPrivateClipboard
{
    Task<ClipboardWriteResult> WriteAsync(ForegroundTargetSnapshot expectedTarget, uint expectedSequence, string text, Guid owner);

    Task<PrivateCopyOutcome> ReplaceAsync(Guid? owner, string? replacementText);
}

internal sealed class MonitorPrivateClipboard : IPrivateClipboard
{
    private readonly ClipboardChangeMonitor _monitor;

    public MonitorPrivateClipboard(ClipboardChangeMonitor monitor)
    {
        ArgumentNullException.ThrowIfNull(monitor);
        _monitor = monitor;
    }

    public Task<ClipboardWriteResult> WriteAsync(ForegroundTargetSnapshot expectedTarget, uint expectedSequence, string text, Guid owner) =>
        _monitor.WritePrivateTextIfSequenceMatchesAsync(expectedTarget, expectedSequence, text, owner);

    public Task<PrivateCopyOutcome> ReplaceAsync(Guid? owner, string? replacementText) => _monitor.ReplacePrivateCopyAsync(owner, replacementText);
}
