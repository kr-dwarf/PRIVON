using System.Runtime.CompilerServices;

namespace Privon.Detection.Detectors;

/// <summary>
/// Where the REAL Global e-mail detector reports an address in a scan, for a country pack that must know whether one of its own values lies inside, or overlaps, an address.
/// The answer is the detector's own (its "(at)" and "(dot)" spellings, its boundary rules, no length limit): no pack keeps a second e-mail grammar. The detector runs at most once
/// per <see cref="DetectionContext"/> (the context is shared by every detector of one scan), the spans are kept sorted, and a lookup is a binary search that visits only the
/// spans that overlap the asked range, so no pack rescans the input for each of its candidates.
/// </summary>
public static class GlobalEmailAddressSpans
{
    private static readonly EmailDetector Email = new();

    private sealed class Spans(int[] starts, int[] ends, int[] maxEndUpTo)
    {
        public int[] Starts { get; } = starts;

        public int[] Ends { get; } = ends;

        /// <summary>The largest end among the spans up to this position in the sorted order (non-decreasing).</summary>
        public int[] MaxEndUpTo { get; } = maxEndUpTo;
    }

    private static readonly ConditionalWeakTable<DetectionContext, Spans> Cache = new();

    /// <summary>The addresses that overlap [<paramref name="start"/>, <paramref name="end"/>) in the raw text, in position order (start and end are raw UTF-16 offsets).</summary>
    public static IReadOnlyList<(int Start, int End)> Overlapping(DetectionContext context, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(context);
        var spans = Cache.GetValue(context, Build);
        if (spans.Starts.Length == 0) return [];

        int first = FirstIndex(spans.MaxEndUpTo, v => v > start);                 // the first span that can reach the range
        int stop = FirstIndex(spans.Starts, v => v >= end);                       // spans from here on start after the range
        List<(int, int)>? found = null;
        for (int i = first; i < stop; i++)
        {
            if (spans.Ends[i] <= start) continue;                                 // it ends before the range (an earlier, longer span made the prefix maximum large)
            (found ??= []).Add((spans.Starts[i], spans.Ends[i]));
        }

        return found ?? [];
    }

    /// <summary>
    /// The range a value that must stay at its own level has to cover so that no part of an address overlapping it is left in clear: the value together with every address that
    /// overlaps it (the address, when the value is inside it). The value itself when no address overlaps it.
    /// </summary>
    public static (int Start, int Length) Widen(DetectionContext context, int start, int length)
    {
        int from = start, to = start + length;
        foreach (var (s, e) in Overlapping(context, start, start + length))
        {
            from = Math.Min(from, s);
            to = Math.Max(to, e);
        }

        return (from, to - from);
    }

    /// <summary>The first index whose value satisfies a predicate that is false and then true along a non-decreasing array, or the length.</summary>
    private static int FirstIndex(int[] values, Func<int, bool> predicate)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (predicate(values[mid])) hi = mid;
            else lo = mid + 1;
        }

        return lo;
    }

    private static Spans Build(DetectionContext context)
    {
        var found = Email.Detect(context).Select(c => (c.Span.Start, c.Span.End)).OrderBy(x => x.Start).ToArray();
        var starts = new int[found.Length];
        var ends = new int[found.Length];
        var maxEnd = new int[found.Length];
        int running = 0;
        for (int i = 0; i < found.Length; i++)
        {
            starts[i] = found[i].Start;
            ends[i] = found[i].End;
            running = Math.Max(running, found[i].End);
            maxEnd[i] = running;
        }

        return new Spans(starts, ends, maxEnd);
    }
}
