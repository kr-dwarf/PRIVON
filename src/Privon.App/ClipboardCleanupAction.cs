using Privon.Windows;

namespace Privon.App;

internal enum CleanupResult
{
    /// <summary>The clipboard now holds the protected text, confirmed by reading it back.</summary>
    Replaced,
    NothingToProtect,
    ClipboardUnavailable,
    /// <summary>The protected text was not confirmed on the clipboard.</summary>
    WriteFailed,
    ReplacedWithoutUndo,
    TooLongToUndo,
    Unconfirmed,
    MarkedToBeLeftAlone,
}

/// <summary>
/// 0.6.0 (docs/lifetime.md §5) -- the user's own request to replace the clipboard's text with its protected form, and the one read the reminder may ask
/// for. Both run under the operation gate of the protection pipeline and use its guarded read; the write is guarded by the sequence of what was read, so
/// a newer copy is never written over. It is not limited to AI apps: the user asked.
/// </summary>
internal sealed class ClipboardCleanupAction
{
    private const int Attempts = 3;
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    private readonly IClipboardReadTransport _read;
    private readonly IClipboardWriteTransport _write;
    private readonly IClipboardOperationGate _gate;
    private readonly IForegroundTargetCapture _capture;
    private readonly ClipboardPrivacyProcessor _processor;
    private readonly Action<uint> _noteOwnWrite;
    private readonly Func<TimeSpan, Task> _delay;

    public ClipboardCleanupAction(
        IClipboardReadTransport read, IClipboardWriteTransport write, IClipboardOperationGate gate, IForegroundTargetCapture capture,
        ClipboardPrivacyProcessor processor, Action<uint> noteOwnWrite, Action<uint>? noteUnconfirmedWrite = null, Func<bool>? isMarked = null,
        Func<TimeSpan, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(processor);
        ArgumentNullException.ThrowIfNull(noteOwnWrite);
        _read = read;
        _write = write;
        _gate = gate;
        _capture = capture;
        _processor = processor;
        _noteOwnWrite = noteOwnWrite;
        _delay = delay ?? Task.Delay;
    }

    public async Task<CleanupResult> ReplaceWithProtectedAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // The tray menu may still be closing: a window that changed between the read and the write is tried again, anything else is not.
            for (int attempt = 1; ; attempt++)
            {
                var target = _capture.Capture();
                if (await ReadAsync(target).ConfigureAwait(false) is not { } snapshot) return CleanupResult.ClipboardUnavailable;
                if (_processor.ProtectEverything(target, snapshot) is not { } plan) return CleanupResult.NothingToProtect;

                var result = await _write.WriteTextIfSequenceMatchesAsync(target, snapshot.SequenceNumber, plan.ReplacementText).ConfigureAwait(false);
                if (ClipboardWriteResultClassifier.IsRewriteVerified(result))
                {
                    plan.Confirmed?.Invoke();
                    _noteOwnWrite(result.ResultSequence ?? 0);
                    return CleanupResult.Replaced;
                }

                if (result.Outcome != ClipboardWriteOutcome.TargetChanged || result.ClipboardMutated || attempt == Attempts) return CleanupResult.WriteFailed;
                await _delay(Settle).ConfigureAwait(false);
            }
        }
        catch
        {
            return CleanupResult.WriteFailed;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>True only when the clipboard still holds the content with that sequence and something in it would be protected or asked about.</summary>
    public async Task<bool> HoldsPersonalInformationAsync(uint sequence, Func<bool> stillWanted)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await ReadAsync(_capture.Capture()).ConfigureAwait(false) is { } snapshot
                && snapshot.SequenceNumber == sequence
                && _processor.FindSensitive(snapshot.Text).Count > 0;
        }
        catch
        {
            return false;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<ClipboardTextSnapshot?> ReadAsync(ForegroundTargetSnapshot target)
    {
        if (!target.IsResolved) return null;
        var read = await _read.ReadTextSnapshotAsync(target).ConfigureAwait(false);
        return read.Outcome == ClipboardReadOutcome.Success && read.Snapshot is { HasReliableSequence: true } snapshot ? snapshot : null;
    }
}
