namespace Privon.Detection.Restoration;

/// <summary>The time used to measure how long something has been kept: it never goes back when the system clock is set back, because it also
/// counts with the machine's own counter, and it follows the system clock forward (a computer that slept). Thread-safe.</summary>
public sealed class SteadyClock(Func<DateTimeOffset> wall, Func<long> milliseconds)
{
    private readonly object _gate = new();
    private (DateTimeOffset Time, long Counter)? _last;

    public SteadyClock() : this(static () => DateTimeOffset.UtcNow, static () => Environment.TickCount64) { }

    public DateTimeOffset Now()
    {
        lock (_gate)
        {
            var counter = milliseconds();
            var time = wall();
            if (_last is { } last)
            {
                var counted = last.Time + TimeSpan.FromMilliseconds(counter - last.Counter);
                if (counted > time) time = counted;
            }

            _last = (time, counter);
            return time;
        }
    }
}
