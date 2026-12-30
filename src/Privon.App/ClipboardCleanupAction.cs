using Privon.Detection.Restoration;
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
    /// <summary>Replaced, but the original could not be kept (the session ended meanwhile).</summary>
    ReplacedWithoutUndo,
    /// <summary>Nothing was changed: the text is too long to be kept for Undo.</summary>
    TooLongToUndo,
    /// <summary>The clipboard was changed but could not be read back; the original is kept for Undo.</summary>
    Unconfirmed,
    /// <summary>Nothing was read or changed: another program marked the content to be left alone.</summary>
    MarkedToBeLeftAlone,
    /// <summary>PRIVON's restored copy is no longer on the clipboard (taken back, emptied or already copied over); nothing else was replaced.</summary>
    RestoredCopyTakenBack,
    /// <summary>The clipboard holds something else than when the clean-up was asked for: nothing was changed.</summary>
    ClipboardChanged,
    /// <summary>The user did not confirm: nothing was read or changed by the clean-up.</summary>
    Cancelled,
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
    private readonly Func<bool>? _isMarked;
    private readonly Func<ForegroundTargetSnapshot, Func<bool>, Task<ClipboardTextReadResult>>? _readIfStillWanted;
    private readonly Func<uint>? _currentSequence;

    public ClipboardCleanupAction(
        IClipboardReadTransport read, IClipboardWriteTransport write, IClipboardOperationGate gate, IForegroundTargetCapture capture,
        ClipboardPrivacyProcessor processor, Action<uint> noteOwnWrite, Func<bool>? isMarked = null,
        Func<ForegroundTargetSnapshot, Func<bool>, Task<ClipboardTextReadResult>>? readIfStillWanted = null, Func<TimeSpan, Task>? delay = null,
        Func<uint>? currentSequence = null)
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
        _isMarked = isMarked;
        _readIfStillWanted = readIfStillWanted;
        _delay = delay ?? Task.Delay;
        _currentSequence = currentSequence;
    }

    /// <summary>Whether the clipboard still is what the user was asked about; an unknown number proves nothing.</summary>
    internal static bool StillAsked(uint asked, uint current) => asked != 0 && asked == current;

    public async Task<CleanupResult> ReplaceWithProtectedAsync(uint asked = 0)
    {
        // What the user asked about is what is on the clipboard now, not what may be there once the gate is free. 0: not known.
        uint atRequest = asked != 0 ? asked : _currentSequence?.Invoke() ?? 0;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            // The tray menu may still be closing: a window that changed between the read and the write is tried again, anything else is not.
            uint? pinned = atRequest == 0 ? null : atRequest;
            for (int attempt = 1; ; attempt++)
            {
                // A password manager's mark, among others: rewriting it would turn the content into an ordinary one.
                if (IsMarked()) return CleanupResult.MarkedToBeLeftAlone;

                var target = _capture.Capture();
                if (await ReadAsync(target, () => !IsMarked()).ConfigureAwait(false) is not { } snapshot)
                    return IsMarked() ? CleanupResult.MarkedToBeLeftAlone : CleanupResult.ClipboardUnavailable;
                // The retry is for the window only. A copy made after the user asked -- before the first read or between two -- is left as it is.
                if (pinned is { } first && snapshot.SequenceNumber != first) return CleanupResult.WriteFailed;
                pinned = snapshot.SequenceNumber;
                // What was cut may be nowhere else: it is replaced only when it can be kept for Undo.
                if (snapshot.Text.Length > SessionVault.MaxUndoLength) return CleanupResult.TooLongToUndo;
                if (_processor.ProtectEverything(target, snapshot) is not { } plan) return CleanupResult.NothingToProtect;

                var result = await _write.WriteTextIfSequenceMatchesAsync(target, snapshot.SequenceNumber, plan.ReplacementText).ConfigureAwait(false);
                if (ClipboardWriteResultClassifier.IsRewriteVerified(result))
                {
                    plan.Confirmed?.Invoke();
                    _noteOwnWrite(result.ResultSequence ?? 0);
                    return _processor.CanUndo(snapshot.Text, plan.ReplacementText) ? CleanupResult.Replaced : CleanupResult.ReplacedWithoutUndo;
                }

                if (result.ClipboardMutated)
                {
                    // Nothing is noted as PRIVON's own: a write that was not read back is announced by the monitor like any copy, and noting it here
                    // could make a newer copy stale.
                    plan.KeepForUndo?.Invoke(result.EmptiedSequence ?? 0);
                    return _processor.CanUndo(snapshot.Text, plan.ReplacementText) ? CleanupResult.Unconfirmed : CleanupResult.WriteFailed;
                }

                if (result.Outcome != ClipboardWriteOutcome.TargetChanged || attempt == Attempts) return CleanupResult.WriteFailed;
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

    /// <summary>True only when the clipboard still holds the content with that sequence and something in it would be protected or asked about. Nothing is
    /// read once <paramref name="stillWanted"/> says no: it is asked after the gate is free, and again by the read itself inside the open clipboard.</summary>
    public async Task<bool> HoldsPersonalInformationAsync(uint sequence, Func<bool> stillWanted)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!stillWanted()) return false;   // cancelled, switched off or replaced while waiting for the gate
            return await ReadAsync(_capture.Capture(), stillWanted).ConfigureAwait(false) is { } snapshot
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

    /// <summary>What to say when PRIVON's restored copy was taken back just before the clean-up ran.</summary>
    internal static CleanupResult AfterTakeBack(bool heldCopy, bool stillHeld, CleanupResult result) =>
        heldCopy && !stillHeld && result is CleanupResult.NothingToProtect or CleanupResult.ClipboardUnavailable
            ? CleanupResult.RestoredCopyTakenBack
            : result;

    private bool IsMarked() => _isMarked?.Invoke() == true;

    private async Task<ClipboardTextSnapshot?> ReadAsync(ForegroundTargetSnapshot target, Func<bool> stillWanted)
    {
        if (!target.IsResolved || !stillWanted()) return null;
        var read = _readIfStillWanted is { } guarded
            ? await guarded(target, stillWanted).ConfigureAwait(false)
            : await _read.ReadTextSnapshotAsync(target).ConfigureAwait(false);
        return read.Outcome == ClipboardReadOutcome.Success && read.Snapshot is { HasReliableSequence: true } snapshot ? snapshot : null;
    }
}
