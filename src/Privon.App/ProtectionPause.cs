namespace Privon.App;

/// <summary>
/// 0.5.0 (docs/restoration.md §8) -- protection paused by the user for <see cref="Duration"/>. Never stored: a restart starts unpaused. Thread-safe;
/// <see cref="Changed"/> and <see cref="Resumed"/> are raised outside the lock.
/// </summary>
internal sealed class ProtectionPause : IDisposable
{
    internal static readonly TimeSpan Duration = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _timer;

    public ProtectionPause(Func<TimeSpan, CancellationToken, Task>? delay = null) => _delay = delay ?? Task.Delay;

    public event EventHandler? Changed;

    /// <summary>A pause ended: the current clipboard should be looked at again.</summary>
    public event EventHandler? Resumed;

    public bool IsPaused
    {
        get { lock (_gate) return _timer is not null; }
    }

    public void Pause()
    {
        CancellationTokenSource timer;
        lock (_gate)
        {
            _timer?.Cancel();
            _timer = timer = new CancellationTokenSource();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        _ = ResumeAfterAsync(timer);
    }

    public void Resume() => End(null);

    private async Task ResumeAfterAsync(CancellationTokenSource timer)
    {
        try
        {
            await _delay(Duration, timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        End(timer);
    }

    // With a timer, only that pause is ended: an older timer never ends a newer pause.
    private void End(CancellationTokenSource? only)
    {
        lock (_gate)
        {
            if (_timer is null || (only is not null && !ReferenceEquals(_timer, only))) return;
            _timer.Cancel();
            _timer = null;
        }

        Changed?.Invoke(this, EventArgs.Empty);
        Resumed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Cancel();
            _timer = null;
        }
    }
}
