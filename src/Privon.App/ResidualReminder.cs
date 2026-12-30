using Privon.Windows;

namespace Privon.App;

internal enum ReminderKind
{
    /// <summary>A copy PRIVON checked in front of a supported AI app is still on the clipboard with the original text.</summary>
    OriginalRemains,
    /// <summary>A copy made outside AI apps holds personal information (only when the user asked for that check).</summary>
    CopiedOutsideAiApps,
}

/// <summary>
/// 0.6.0 (docs/lifetime.md §5) -- says, once and without any value, that a copy still holds original text after the time the user chose. It changes
/// nothing on the clipboard. It learns that a check left the original there from the same events the protection status is built from; only when the user
/// asked for it does it have a copy made outside AI apps read, once, at that time. Off unless chosen. A new copy, a pause, a change of the choice or the
/// end of the session cancels what was timed. It holds no clipboard text. Thread-safe.
/// </summary>
internal sealed class ResidualReminder : IClipboardDiagnosticRecorder, IDisposable
{
    private readonly Func<LifetimeSettings> _settings;
    private readonly Func<uint> _currentSequence;
    private readonly Func<uint, Func<bool>, Task<bool>> _holdsPersonalInformation;
    private readonly Func<bool> _isPaused;
    private readonly IClipboardDiagnosticRecorder? _inner;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _gate = new();
    private CancellationTokenSource? _timer;
    private Task _timed = Task.CompletedTask;
    // The latest announced copy (attempt and clipboard sequence) and the sequence of the copy the monitor last reported: a result counts only when they agree,
    // whichever of the two reaches here first.
    private long _latestAttempt;
    private uint? _announcedSequence;
    private uint? _copySequence;
    private uint _said;
    private bool _disposed;

    public ResidualReminder(
        Func<LifetimeSettings> settings, Func<uint> currentSequence, Func<uint, Func<bool>, Task<bool>> holdsPersonalInformation, Func<bool> isPaused,
        IClipboardDiagnosticRecorder? inner = null, Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(currentSequence);
        ArgumentNullException.ThrowIfNull(holdsPersonalInformation);
        ArgumentNullException.ThrowIfNull(isPaused);
        _settings = settings;
        _currentSequence = currentSequence;
        _holdsPersonalInformation = holdsPersonalInformation;
        _isPaused = isPaused;
        _inner = inner;
        _delay = delay ?? Task.Delay;
    }

    public event EventHandler<ReminderKind>? Due;

    /// <summary>Completes when everything timed so far has run or been cancelled.</summary>
    internal Task Settled
    {
        get { lock (_gate) return _timed; }
    }

    /// <summary>A new copy: what was timed no longer describes the clipboard. A copy of text may be checked later, if the user asked for that.</summary>
    public void OnCopy(ClipboardChangeNotification notification)
    {
        lock (_gate) _copySequence = notification.SequenceNumber;
        var settings = _settings();
        bool check = settings.ReminderMinutes is not null && settings.CheckCopiesOutsideAiApps
            && notification is { HasUnicodeText: true, HasReliableSequence: true, ExcludedFromMonitoring: false } && !_isPaused();
        if (check) Time(ReminderKind.CopiedOutsideAiApps, notification.SequenceNumber, settings.ReminderMinutes!.Value);
        else Cancel();
    }

    public void Record(ClipboardDiagnosticEvent diagnosticEvent)
    {
        ArgumentNullException.ThrowIfNull(diagnosticEvent);
        try
        {
            Observe(diagnosticEvent);
        }
        catch
        {
            // a reminder never affects the protection that reports to it
        }

        _inner?.Record(diagnosticEvent);
    }

    private void Observe(ClipboardDiagnosticEvent e)
    {
        if (e.Stage == ClipboardDiagnosticStage.AppClipboardChangeReceived)
        {
            lock (_gate)
            {
                if (e.AttemptId > _latestAttempt)
                {
                    _latestAttempt = e.AttemptId;
                    _announcedSequence = e.SequenceNumber;
                }
            }

            return;
        }

        if (e.Stage != ClipboardDiagnosticStage.AttemptTerminal || e.Terminal is not { } terminal) return;
        lock (_gate)
        {
            // a late result of an older copy says nothing about this one
            if (e.AttemptId < _latestAttempt || (_copySequence is { } copy && _announcedSequence != copy)) return;
        }

        switch (terminal)
        {
            // found and left there: the write was refused, or a decision is still open
            case ClipboardDiagnosticTerminalReason.WriteRejected:
            case ClipboardDiagnosticTerminalReason.WriteSkippedUnreliableSequence:
            case ClipboardDiagnosticTerminalReason.DecisionPending:
            case ClipboardDiagnosticTerminalReason.DecisionTooLarge:
                if (_settings().ReminderMinutes is { } minutes && !_isPaused()) Time(ReminderKind.OriginalRemains, _currentSequence(), minutes);
                break;

            // protected, nothing to protect, or left by the user's own choice
            case ClipboardDiagnosticTerminalReason.Success:
            case ClipboardDiagnosticTerminalReason.NoActionRequired:
            case ClipboardDiagnosticTerminalReason.DecisionKeptOriginal:
                Cancel();
                break;
        }
    }

    private void Time(ReminderKind kind, uint sequence, int minutes)
    {
        CancellationTokenSource timer;
        lock (_gate)
        {
            _timer?.Cancel();
            if (_disposed || sequence == 0 || sequence == _said) { _timer = null; return; }
            _timer = timer = new CancellationTokenSource();
        }

        var fired = FireAsync(kind, sequence, TimeSpan.FromMinutes(minutes), timer);
        lock (_gate) _timed = Task.WhenAll(_timed, fired);
    }

    private async Task FireAsync(ReminderKind kind, uint sequence, TimeSpan wait, CancellationTokenSource timer)
    {
        try
        {
            await _delay(wait, timer.Token).ConfigureAwait(false);
            if (!StillStands(kind, sequence, timer)) return;
            if (kind == ReminderKind.CopiedOutsideAiApps)
            {
                if (!await _holdsPersonalInformation(sequence, () => StillStands(kind, sequence, timer)).ConfigureAwait(false) || !StillStands(kind, sequence, timer)) return;
            }

            lock (_gate)
            {
                if (!ReferenceEquals(_timer, timer)) return;
                _timer = null;
                _said = sequence;   // once for a copy, also when that copy is checked again
            }

            Due?.Invoke(this, kind);
        }
        catch
        {
            // cancelled, or the check failed: nothing is said
        }
    }

    private bool StillStands(ReminderKind kind, uint sequence, CancellationTokenSource timer)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_timer, timer) || timer.IsCancellationRequested) return false;
        }

        var settings = _settings();
        return !_isPaused() && settings.ReminderMinutes is not null && (kind != ReminderKind.CopiedOutsideAiApps || settings.CheckCopiesOutsideAiApps)
            && _currentSequence() == sequence;
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _timer?.Cancel();
            _timer = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer?.Cancel();
            _timer = null;
        }
    }
}
