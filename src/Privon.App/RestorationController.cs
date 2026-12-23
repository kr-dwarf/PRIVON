using Privon.Detection.Restoration;
using Privon.Windows;

namespace Privon.App;

internal enum RestorationResult
{
    Done,
    /// <summary>Nothing in the copied text can be filled in with the choices made.</summary>
    NothingToRestore,
    /// <summary>There is no protection to undo (none happened, or the session ended).</summary>
    NothingToUndo,
    /// <summary>The clipboard holds something else than the last protected text.</summary>
    ClipboardNoLongerProtected,
    /// <summary>Another copy happened after the preview was shown.</summary>
    ClipboardChanged,
    ClipboardUnavailable,
    /// <summary>PRIVON's own window was not in front, so no original value was written (a supported AI app, or an app that cannot be identified, may be).</summary>
    NotInFront,
    WriteFailed,
    /// <summary>The copied text cannot be added as a value to protect.</summary>
    InvalidValue,
}

internal enum RestorationNotice
{
    /// <summary>A copy holding original values could not be taken back: it may still be on the clipboard.</summary>
    CopyMayRemain,
    /// <summary>A copy left by an earlier run was removed at startup.</summary>
    LeftoverRemoved,
}

/// <summary>The text a preview was made from. Personal information never appears in <see cref="ToString"/>.</summary>
internal sealed record RestorePreview(string SourceText, uint Sequence, RestorePlan Plan)
{
    public override string ToString() => $"{nameof(RestorePreview)} {{ {nameof(Plan)} = {Plan} }}";
}

/// <summary>
/// 0.5.0 (docs/restoration.md §4-§7) -- the user's own actions on the session memory: preview and restore an AI answer, undo the last protection, add a value to
/// protect, and take back every copy of original values PRIVON placed. Original values are written only while PRIVON's own window is in front, only with the
/// private formats, and are replaced again after <see cref="CopyLifetime"/> or when the session ends. Clipboard actions run under the operation gate that the
/// protection pipeline uses; taking a copy back does not wait for it.
/// </summary>
internal sealed class RestorationController : IDisposable
{
    internal static readonly TimeSpan CopyLifetime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TakeBackRetryInterval = TimeSpan.FromMilliseconds(200);
    private const int TakeBackAttempts = 6;

    private readonly SessionVault _vault;
    private readonly IClipboardOperationGate _gate;
    private readonly IForegroundTargetCapture _capture;
    private readonly IClipboardReadTransport _read;
    private readonly IPrivateClipboard _clipboard;
    private readonly Action<uint> _noteOwnWrite;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly uint _ownProcessId;

    private readonly object _sync = new();
    private Outstanding? _outstanding;
    private Task _takingBack = Task.CompletedTask;
    private long _endedSessions;
    private bool _disposed;

    private sealed record Outstanding(Guid Owner, string Replacement, CancellationTokenSource Timer);

    public RestorationController(
        SessionVault vault,
        IClipboardOperationGate gate,
        IForegroundTargetCapture capture,
        IClipboardReadTransport read,
        IPrivateClipboard clipboard,
        Action<uint> noteOwnWrite,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        uint? ownProcessId = null)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(noteOwnWrite);
        _vault = vault;
        _gate = gate;
        _capture = capture;
        _read = read;
        _clipboard = clipboard;
        _noteOwnWrite = noteOwnWrite;
        _delay = delay ?? Task.Delay;
        _ownProcessId = ownProcessId ?? (uint)Environment.ProcessId;
        _vault.Ended += OnSessionEnded;
    }

    public event EventHandler<RestorationNotice>? Notice;

    public RestorePlan Plan(string text, RestoreOptions options) => _vault.Plan(text, options);

    public async Task<(RestorationResult Result, RestorePreview? Preview)> PreviewAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var read = await ReadAsync(_capture.Capture()).ConfigureAwait(false);
            if (read is not { } snapshot) return (RestorationResult.ClipboardUnavailable, null);

            var plan = _vault.Plan(snapshot.Text);
            return (RestorationResult.Done, new RestorePreview(snapshot.Text, snapshot.SequenceNumber, plan));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RestorationResult> RestoreAsync(RestorePreview preview, RestoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(options);

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var target = _capture.Capture();
            if (!IsOwnWindow(target)) return RestorationResult.NotInFront;
            if (await ReadAsync(target).ConfigureAwait(false) is not { } snapshot) return RestorationResult.ClipboardUnavailable;
            if (!string.Equals(snapshot.Text, preview.SourceText, StringComparison.Ordinal)) return RestorationResult.ClipboardChanged;

            long session = Interlocked.Read(ref _endedSessions);
            var plan = _vault.Plan(snapshot.Text, options);
            if (plan.RestoredCount == 0) return RestorationResult.NothingToRestore;

            // The copy left behind afterwards is the text as it was copied: the AI answer with its tokens.
            return await WriteOriginalsAsync(target, snapshot.SequenceNumber, plan.ResultText, snapshot.Text, session).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RestorationResult> UndoAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var target = _capture.Capture();
            if (!IsOwnWindow(target)) return RestorationResult.NotInFront;

            long session = Interlocked.Read(ref _endedSessions);
            if (!_vault.TryGetLastProtection(out var original, out var written)) return RestorationResult.NothingToUndo;
            if (await ReadAsync(target).ConfigureAwait(false) is not { } snapshot) return RestorationResult.ClipboardUnavailable;
            if (!string.Equals(snapshot.Text, written, StringComparison.Ordinal)) return RestorationResult.ClipboardNoLongerProtected;

            return await WriteOriginalsAsync(target, snapshot.SequenceNumber, original, written, session).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<RestorationResult> ProtectCopiedValueAsync(UserValueKind kind)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (await ReadAsync(_capture.Capture()).ConfigureAwait(false) is not { } snapshot) return RestorationResult.ClipboardUnavailable;
            if (!_vault.AddUserValue(kind, snapshot.Text)) return RestorationResult.InvalidValue;

            // The value just copied is on the clipboard: bringing a supported AI to the front must evaluate it again.
            _noteOwnWrite(snapshot.HasReliableSequence ? snapshot.SequenceNumber : 0);
            return RestorationResult.Done;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void ForgetAll() => _vault.Clear();

    /// <summary>Completes when no take-back started so far is still running.</summary>
    public Task WaitForCleanupAsync()
    {
        lock (_sync) return _takingBack;
    }

    /// <summary>At startup: PRIVON's mark on the clipboard means an earlier run left original values there.</summary>
    public async Task CleanUpLeftoverAsync()
    {
        var outcome = await _clipboard.ReplaceAsync(owner: null, replacementText: null).ConfigureAwait(false);
        if (outcome is PrivateCopyOutcome.Cleared or PrivateCopyOutcome.Replaced)
        {
            _noteOwnWrite(0);
            Raise(RestorationNotice.LeftoverRemoved);
        }
    }

    private async Task<ClipboardTextSnapshot?> ReadAsync(ForegroundTargetSnapshot target)
    {
        if (!target.IsResolved) return null;
        var read = await _read.ReadTextSnapshotAsync(target).ConfigureAwait(false);
        return read.Outcome == ClipboardReadOutcome.Success && read.Snapshot is { HasReliableSequence: true } snapshot ? snapshot : null;
    }

    private bool IsOwnWindow(ForegroundTargetSnapshot target) => target.IsResolved && target.ProcessId == _ownProcessId;

    private async Task<RestorationResult> WriteOriginalsAsync(ForegroundTargetSnapshot target, uint sequence, string originals, string replacement, long session)
    {
        var owner = Guid.NewGuid();
        CancelTimer();
        var result = await _clipboard.WriteAsync(target, sequence, originals, owner).ConfigureAwait(false);
        if (!ClipboardWriteResultClassifier.IsRewriteVerified(result))
        {
            // Whatever part of it did reach the clipboard is taken back at once.
            if (result.ClipboardMutated)
            {
                Arm(owner, replacement, lifetime: null);
                await TakeBackAsync().ConfigureAwait(false);
            }

            return RestorationResult.WriteFailed;
        }

        _noteOwnWrite(result.ResultSequence ?? 0);
        Arm(owner, replacement, CopyLifetime);

        // The session ended while the write was under way (a lock): the copy must not stay.
        if (session != Interlocked.Read(ref _endedSessions))
        {
            await TakeBackAsync().ConfigureAwait(false);
            return RestorationResult.WriteFailed;
        }

        return RestorationResult.Done;
    }

    private void Arm(Guid owner, string replacement, TimeSpan? lifetime)
    {
        var timer = new CancellationTokenSource();
        lock (_sync) _outstanding = new Outstanding(owner, replacement, timer);
        if (lifetime is { } wait) _ = TakeBackAfterAsync(wait, timer.Token);
    }

    private async Task TakeBackAfterAsync(TimeSpan lifetime, CancellationToken cancelled)
    {
        try
        {
            await _delay(lifetime, cancelled).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (!cancelled.IsCancellationRequested) await TakeBackAsync().ConfigureAwait(false);
    }

    private void CancelTimer()
    {
        lock (_sync)
        {
            _outstanding?.Timer.Cancel();
            _outstanding = null;
        }
    }

    /// <summary>Replaces the copy of original values with its protected form, or empties the clipboard; tells the user when neither worked.</summary>
    public Task TakeBackAsync()
    {
        lock (_sync)
        {
            if (_outstanding is not { } copy) return _takingBack;
            _outstanding = null;
            copy.Timer.Cancel();
            var previous = _takingBack;
            _takingBack = Task.Run(async () =>
            {
                await previous.ConfigureAwait(false);
                await TakeBackAsync(copy).ConfigureAwait(false);
            });
            return _takingBack;
        }
    }

    private async Task TakeBackAsync(Outstanding copy)
    {
        try
        {
            var outcome = PrivateCopyOutcome.Unavailable;
            for (int attempt = 1; attempt <= TakeBackAttempts && outcome == PrivateCopyOutcome.Unavailable; attempt++)
            {
                if (attempt > 1) await _delay(TakeBackRetryInterval, CancellationToken.None).ConfigureAwait(false);
                // The last attempt gives up on leaving the protected text and only takes the values away.
                outcome = await _clipboard.ReplaceAsync(copy.Owner, attempt == TakeBackAttempts ? null : copy.Replacement).ConfigureAwait(false);
            }

            if (outcome == PrivateCopyOutcome.Unavailable)
            {
                // Kept, so a later session end or startup can try again.
                lock (_sync) _outstanding ??= copy with { Timer = new CancellationTokenSource() };
                Raise(RestorationNotice.CopyMayRemain);
            }
            else if (outcome != PrivateCopyOutcome.NotOwned)
            {
                _noteOwnWrite(0);
            }
        }
        catch
        {
            Raise(RestorationNotice.CopyMayRemain);
        }
    }

    private void OnSessionEnded(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref _endedSessions);
        _ = TakeBackAsync();
    }

    private void Raise(RestorationNotice notice)
    {
        try { Notice?.Invoke(this, notice); }
        catch { /* a failing listener must not stop the cleanup */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vault.Ended -= OnSessionEnded;
        lock (_sync) _outstanding?.Timer.Cancel();
    }
}
