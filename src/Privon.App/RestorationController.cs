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
    /// <summary>0.6.0: longer than the text PRIVON keeps (docs/lifetime.md §3); nothing was taken into a preview or written.</summary>
    TooLarge,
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
/// private formats, and are replaced again after <see cref="CopyLifetime"/> (or the time the user chose) or when the session ends. A copy stays tracked until the clipboard no longer carries
/// PRIVON's mark; while it cannot be removed it is retried and the user is told. The text left in a copy's place is never a text that holds original values.
/// Clipboard actions run under the operation gate that the protection pipeline uses; taking a copy back does not wait for it.
/// </summary>
internal sealed class RestorationController : IDisposable
{
    internal static readonly TimeSpan CopyLifetime = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TakeBackRetryInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan SlowRetryInterval = TimeSpan.FromSeconds(5);
    private const int TakeBackAttempts = 6;

    private readonly SessionVault _vault;
    private readonly IClipboardOperationGate _gate;
    private readonly IForegroundTargetCapture _capture;
    private readonly IClipboardReadTransport _read;
    private readonly IPrivateClipboard _clipboard;
    private readonly Action<uint> _noteOwnWrite;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly uint _ownProcessId;
    private readonly Func<TimeSpan> _copyLifetime;
    private readonly CancellationTokenSource _stopped = new();

    private readonly object _sync = new();
    private Outstanding? _outstanding;
    private Task _takingBack = Task.CompletedTask;
    private Task _writing = Task.CompletedTask;
    private long _endedSessions;
    private EventHandler<RestorationNotice>? _noticeListeners;
    private readonly List<RestorationNotice> _unheard = [];
    private bool _disposed;

    // Owner null: any PRIVON mark (a copy left by an earlier run). Originals null: not known (the same case).
    private sealed record Outstanding(Guid? Owner, string? Originals, string? Replacement, CancellationTokenSource Timer);

    public RestorationController(
        SessionVault vault,
        IClipboardOperationGate gate,
        IForegroundTargetCapture capture,
        IClipboardReadTransport read,
        IPrivateClipboard clipboard,
        Action<uint> noteOwnWrite,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        uint? ownProcessId = null,
        Func<TimeSpan>? copyLifetime = null)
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
        _copyLifetime = copyLifetime ?? (static () => CopyLifetime);
        _vault.Ended += OnSessionEnded;
    }

    /// <summary>A notice raised while nobody listened (a cleanup at startup) is delivered to the first listener.</summary>
    public event EventHandler<RestorationNotice>? Notice
    {
        add
        {
            List<RestorationNotice> waiting;
            lock (_sync)
            {
                _noticeListeners += value;
                waiting = [.. _unheard];
                _unheard.Clear();
            }

            foreach (var notice in waiting) value?.Invoke(this, notice);
        }
        remove
        {
            lock (_sync) _noticeListeners -= value;
        }
    }

    /// <summary>The session ended (lock, logoff, exit, forget, idle): anything showing its values should close.</summary>
    public event EventHandler? SessionEnded;

    /// <summary>True while a copy of original values may still be on the clipboard.</summary>
    public bool HoldsCopy
    {
        get { lock (_sync) return _outstanding is not null; }
    }

    public RestorePlan Plan(string text, RestoreOptions options) => _vault.Plan(text, options);

    public async Task<(RestorationResult Result, RestorePreview? Preview)> PreviewAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var read = await ReadAsync(_capture.Capture()).ConfigureAwait(false);
            if (read is not { } snapshot) return (RestorationResult.ClipboardUnavailable, null);

            var source = WithoutOwnCopy(snapshot.Text);
            if (source.Length > SessionVault.MaxUndoLength) return (RestorationResult.TooLarge, null);
            return (RestorationResult.Done, new RestorePreview(source, snapshot.SequenceNumber, _vault.Plan(source)));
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
        var writing = BeginWriting();
        try
        {
            var target = _capture.Capture();
            if (!IsOwnWindow(target)) return RestorationResult.NotInFront;
            if (await ReadAsync(target).ConfigureAwait(false) is not { } snapshot) return RestorationResult.ClipboardUnavailable;

            // The AI answer with its tokens, also when the clipboard already holds the copy restored from it.
            var source = WithoutOwnCopy(snapshot.Text);
            if (!string.Equals(source, preview.SourceText, StringComparison.Ordinal)) return RestorationResult.ClipboardChanged;

            long session = Interlocked.Read(ref _endedSessions);
            var plan = _vault.Plan(source, options);
            if (plan.RestoredCount == 0) return RestorationResult.NothingToRestore;
            if (plan.ResultText.Length > SessionVault.MaxUndoLength) return RestorationResult.TooLarge;

            return await WriteOriginalsAsync(owner => _clipboard.WriteAsync(target, snapshot.SequenceNumber, plan.ResultText, owner), plan.ResultText, source,
                session).ConfigureAwait(false);
        }
        finally
        {
            writing.TrySetResult();
            _gate.Release();
        }
    }

    public async Task<RestorationResult> UndoAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        var writing = BeginWriting();
        try
        {
            var target = _capture.Capture();
            if (!IsOwnWindow(target)) return RestorationResult.NotInFront;

            long session = Interlocked.Read(ref _endedSessions);
            if (!_vault.TryGetLastProtection(out var original, out var written, out uint emptied)) return RestorationResult.NothingToUndo;
            if (await ReadAsync(target).ConfigureAwait(false) is not { } snapshot)
            {
                // Nothing readable. Only when the last write failed and left the clipboard empty may the original go back there -- into that same empty
                // clipboard: a copy, or an emptying since then, refuses it.
                if (emptied == 0) return RestorationResult.ClipboardUnavailable;
                return await WriteOriginalsAsync(owner => _clipboard.WriteIfEmptyAsync(target, emptied, original, owner), original, written, session,
                    untouched: RestorationResult.ClipboardUnavailable, leftEmpty: _vault.NoteEmptied).ConfigureAwait(false);
            }

            if (!string.Equals(WithoutOwnCopy(snapshot.Text), written, StringComparison.Ordinal)) return RestorationResult.ClipboardNoLongerProtected;

            return await WriteOriginalsAsync(owner => _clipboard.WriteAsync(target, snapshot.SequenceNumber, original, owner), original, written, session,
                    leftEmpty: _vault.NoteEmptied)
                .ConfigureAwait(false);
        }
        finally
        {
            writing.TrySetResult();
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

    /// <summary>Completes when no write of original values is under way and no take-back started so far is still running.</summary>
    public async Task WaitForCleanupAsync()
    {
        Task writing;
        lock (_sync) writing = _writing;
        await writing.ConfigureAwait(false);

        Task takingBack;
        lock (_sync) takingBack = _takingBack;
        await takingBack.ConfigureAwait(false);
    }

    /// <summary>At startup: PRIVON's mark on the clipboard means an earlier run left original values there.</summary>
    public async Task CleanUpLeftoverAsync()
    {
        var outcome = PrivateCopyOutcome.Unavailable;
        for (int attempt = 1; attempt <= TakeBackAttempts && outcome == PrivateCopyOutcome.Unavailable; attempt++)
        {
            if (attempt > 1) await _delay(TakeBackRetryInterval, CancellationToken.None).ConfigureAwait(false);
            outcome = await _clipboard.ReplaceAsync(owner: null, replacementText: null).ConfigureAwait(false);
        }

        if (outcome is PrivateCopyOutcome.Cleared or PrivateCopyOutcome.Replaced)
            Raise(RestorationNotice.LeftoverRemoved);
        else if (outcome == PrivateCopyOutcome.Unavailable)
            KeepAndRetry(new Outstanding(null, null, null, new CancellationTokenSource()));
    }

    // While the clipboard still holds PRIVON's own copy, the text to work from is the one that copy stands in for -- never the originals themselves.
    private string WithoutOwnCopy(string clipboardText)
    {
        lock (_sync)
        {
            return _outstanding is { Originals: { } originals, Replacement: { } replacement } && string.Equals(clipboardText, originals, StringComparison.Ordinal)
                ? replacement
                : clipboardText;
        }
    }

    private TaskCompletionSource BeginWriting()
    {
        var writing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_sync) _writing = writing.Task;
        return writing;
    }

    private async Task<ClipboardTextSnapshot?> ReadAsync(ForegroundTargetSnapshot target)
    {
        if (!target.IsResolved) return null;
        var read = await _read.ReadTextSnapshotAsync(target).ConfigureAwait(false);
        return read.Outcome == ClipboardReadOutcome.Success && read.Snapshot is { HasReliableSequence: true } snapshot ? snapshot : null;
    }

    private bool IsOwnWindow(ForegroundTargetSnapshot target) => target.IsResolved && target.ProcessId == _ownProcessId;

    // untouched: what to say when the write changed nothing.
    private async Task<RestorationResult> WriteOriginalsAsync(
        Func<Guid, Task<ClipboardWriteResult>> write, string originals, string replacement, long session,
        RestorationResult untouched = RestorationResult.WriteFailed, Action<uint>? leftEmpty = null)
    {
        var owner = Guid.NewGuid();
        // An earlier copy stays tracked until this write is known to have changed the clipboard.
        var result = await write(owner).ConfigureAwait(false);
        // This write is now the one that left the clipboard empty, if it did: the kept original can be tried again into that state.
        if (result.EmptiedSequence is { } nowEmpty) leftEmpty?.Invoke(nowEmpty);
        if (!ClipboardWriteResultClassifier.IsRewriteVerified(result))
        {
            // Whatever part of it did reach the clipboard is taken back at once.
            if (result.ClipboardMutated)
            {
                Arm(owner, originals, replacement, lifetime: null);
                await TakeBackAsync().ConfigureAwait(false);
                return RestorationResult.WriteFailed;
            }

            return untouched;
        }

        _noteOwnWrite(result.ResultSequence ?? 0);
        Arm(owner, originals, replacement, _copyLifetime());

        // The session ended while the write was under way (a lock): the copy must not stay.
        if (session != Interlocked.Read(ref _endedSessions))
        {
            await TakeBackAsync().ConfigureAwait(false);
            return RestorationResult.WriteFailed;
        }

        return RestorationResult.Done;
    }

    private void Arm(Guid owner, string originals, string replacement, TimeSpan? lifetime)
    {
        var timer = new CancellationTokenSource();
        lock (_sync)
        {
            _outstanding?.Timer.Cancel();
            _outstanding = new Outstanding(owner, originals, replacement, timer);
        }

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

    // The clipboard's own change notification follows a replacement, as for any copy: nothing is suppressed, so a copy the user makes right then is never missed.
    private async Task TakeBackAsync(Outstanding copy)
    {
        var outcome = PrivateCopyOutcome.Unavailable;
        try
        {
            for (int attempt = 1; attempt <= TakeBackAttempts && outcome == PrivateCopyOutcome.Unavailable; attempt++)
            {
                if (attempt > 1) await _delay(TakeBackRetryInterval, CancellationToken.None).ConfigureAwait(false);
                // The last attempt gives up on leaving the protected text and only takes the values away.
                outcome = await _clipboard.ReplaceAsync(copy.Owner, attempt == TakeBackAttempts ? null : copy.Replacement).ConfigureAwait(false);
            }
        }
        catch
        {
            outcome = PrivateCopyOutcome.Unavailable;
        }

        if (outcome == PrivateCopyOutcome.Unavailable) KeepAndRetry(copy);
    }

    // The clipboard could not be reached (another program holds it, or Windows is locked): the user is told once, and it is tried again until it works.
    private void KeepAndRetry(Outstanding copy)
    {
        var kept = copy with { Timer = new CancellationTokenSource() };
        lock (_sync)
        {
            if (_outstanding is not null) return;   // a newer copy replaced this one
            _outstanding = kept;
        }

        Raise(RestorationNotice.CopyMayRemain);
        _ = RetryAsync(kept);
    }

    private async Task RetryAsync(Outstanding kept)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(kept.Timer.Token, _stopped.Token);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                await _delay(SlowRetryInterval, linked.Token).ConfigureAwait(false);
                lock (_sync)
                {
                    if (!ReferenceEquals(_outstanding, kept)) return;
                }

                if (await _clipboard.ReplaceAsync(kept.Owner, kept.Replacement).ConfigureAwait(false) == PrivateCopyOutcome.Unavailable) continue;

                lock (_sync)
                {
                    if (ReferenceEquals(_outstanding, kept)) _outstanding = null;
                }

                return;
            }
        }
        catch (OperationCanceledException)
        {
            // The copy was replaced, or PRIVON is stopping.
        }
    }

    private void OnSessionEnded(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref _endedSessions);
        _ = TakeBackAsync();
        try { SessionEnded?.Invoke(this, EventArgs.Empty); }
        catch { /* a failing listener must not stop the cleanup */ }
    }

    private void Raise(RestorationNotice notice)
    {
        EventHandler<RestorationNotice>? listeners;
        lock (_sync)
        {
            listeners = _noticeListeners;
            if (listeners is null) _unheard.Add(notice);
        }

        try { listeners?.Invoke(this, notice); }
        catch { /* a failing listener must not stop the cleanup */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _vault.Ended -= OnSessionEnded;
        _stopped.Cancel();
        lock (_sync) _outstanding?.Timer.Cancel();
    }
}
