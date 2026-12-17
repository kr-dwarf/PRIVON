namespace Privon.Detection.Detectors;

/// <summary>
/// A set of spans (each with a number) that answers "which of them overlap this range" by binary search over the spans sorted by start, so that a country pack's detector that checks
/// many candidates against many spans does not compare every pair (0.4.4: dense input made that quadratic). The spans may overlap one another.
/// </summary>
public sealed class CoverIndex
{
    private readonly int[] _starts;
    private readonly int[] _ends;
    private readonly int[] _numbers;
    private readonly int[] _maxEndUpTo;

    public CoverIndex(IReadOnlyList<(int Start, int End, int Number)> spans)
    {
        ArgumentNullException.ThrowIfNull(spans);
        var sorted = spans.OrderBy(s => s.Start).ToArray();
        _starts = new int[sorted.Length];
        _ends = new int[sorted.Length];
        _numbers = new int[sorted.Length];
        _maxEndUpTo = new int[sorted.Length];
        int running = int.MinValue;
        for (int i = 0; i < sorted.Length; i++)
        {
            _starts[i] = sorted[i].Start;
            _ends[i] = sorted[i].End;
            _numbers[i] = sorted[i].Number;
            running = Math.Max(running, sorted[i].End);
            _maxEndUpTo[i] = running;
        }
    }

    /// <summary>The spans that overlap [start, end) (adjacent spans do not overlap).</summary>
    public IEnumerable<(int Start, int End, int Number)> Overlapping(int start, int end)
    {
        int lo = 0, hi = _starts.Length;
        while (lo < hi)                                             // the first span that can reach start (the greatest end so far is beyond it)
        {
            int mid = (lo + hi) >>> 1;
            if (_maxEndUpTo[mid] > start) hi = mid;
            else lo = mid + 1;
        }

        for (int i = lo; i < _starts.Length && _starts[i] < end; i++)
        {
            if (_ends[i] > start) yield return (_starts[i], _ends[i], _numbers[i]);
        }
    }
}
