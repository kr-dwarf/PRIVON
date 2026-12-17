using System.Runtime.CompilerServices;
using Privon.Core;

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

    /// <summary>
    /// What of a value BELOW Level 3 an address overlapping it leaves to the value. The shared resolver never lets two candidates overlap and prefers the higher level, then more
    /// evidence, then the longer span, so a value that overlaps an address would otherwise cost either the rest of the address or part of the value. A value wholly inside an address
    /// is left to it (the address covers it); a value that contains a whole address stays whole (it covers the address); a value that only overlaps an address keeps the part OUTSIDE
    /// it, without the blanks beside it, so that the address and the rest of the value are both covered; where no address overlaps, the value stays whole. A remainder of fewer than
    /// three letters or digits (a country code, an area code, a single initial) is not a value of its own: the address beside it covers the identifying part.
    /// </summary>
    public static IReadOnlyList<(int Start, int Length)> OutsideParts(DetectionContext context, int start, int length)
    {
        int end = start + length;
        var whole = new[] { (start, length) };
        var overlapping = Overlapping(context, start, end);
        if (overlapping.Count == 0) return whole;

        foreach (var (s, e) in overlapping)
        {
            if (start <= s && e <= end && !(s == start && e == end)) return whole;     // the value covers a whole address: it stays whole
        }

        string text = context.View.RawText;
        var result = new List<(int, int)>(2);
        int at = start;
        foreach (var (s, e) in overlapping)
        {
            if (s > at) AddTrimmed(result, text, at, Math.Min(s, end));
            at = Math.Max(at, e);
            if (at >= end) break;
        }

        if (at < end) AddTrimmed(result, text, at, end);
        return result;
    }

    /// <summary>What a value below Level 3 covers where addresses overlap it: the ranges of the VALUE, and the ranges of an address that lie outside it (an e-mail value of their own).</summary>
    public readonly record struct BelowLevel3Cover(IReadOnlyList<(int Start, int Length)> Values, IReadOnlyList<(int Start, int Length)> EmailRemainders);

    /// <summary>
    /// What a value BELOW Level 3 covers where a Global address overlaps it. A value wholly inside an address is left to it (it follows the E-mail category); a value that contains a
    /// whole address stays whole; with no address it stays whole (all as <see cref="OutsideParts"/>). A LEVEL 2 value that only PARTLY overlaps an address (the address starts or ends
    /// inside it) must not be cut by the e-mail setting: the category of the value is active whatever the e-mail setting is. So the value is kept WHOLE and the part of the address outside
    /// it becomes an e-mail value of its own (replaced when e-mail is on, left when it is off); a remainder of fewer than three letters or digits is not a value. The shared resolver keeps
    /// the longer span, then the better rank, at the same level (a Global detector is legacy and a country pack is a contract detector, so evidence is not consulted): when the whole value
    /// would NOT win against such an address (the address is longer), the value is widened over the address so that it does win and nothing of either is left half in clear.
    /// </summary>
    public static BelowLevel3Cover CoverBelowLevel3(DetectionContext context, int start, int length, RiskLevel level, int valueRank)
    {
        int end = start + length;
        var overlapping = Overlapping(context, start, end);
        var none = (IReadOnlyList<(int, int)>)[];
        if (level != RiskLevel.Level2 || overlapping.Count == 0) return new BelowLevel3Cover(OutsideParts(context, start, length), none);

        foreach (var (s, e) in overlapping)
        {
            bool valueContainsAddress = start <= s && e <= end && !(s == start && e == end);
            bool addressContainsValue = s <= start && end <= e;
            if (valueContainsAddress || addressContainsValue) return new BelowLevel3Cover(OutsideParts(context, start, length), none);
        }

        // Every overlapping address is a partial overlap.
        bool wins = true;
        foreach (var (s, e) in overlapping)
        {
            int addressLength = e - s;
            if (!(length > addressLength || (length == addressLength && valueRank < Email.ResolutionRank))) wins = false;
        }

        if (!wins)
        {
            int from = start, to = end;
            foreach (var (s, e) in overlapping)
            {
                from = Math.Min(from, s);
                to = Math.Max(to, e);
            }

            return new BelowLevel3Cover([(from, to - from)], none);
        }

        string text = context.View.RawText;
        var remainders = new List<(int, int)>(2);
        foreach (var (s, e) in overlapping)
        {
            if (s < start) AddTrimmed(remainders, text, s, start);
            if (e > end) AddTrimmed(remainders, text, end, e);
        }

        return new BelowLevel3Cover([(start, length)], remainders);
    }

    private static void AddTrimmed(List<(int, int)> result, string text, int from, int to)
    {
        while (from < to && char.IsWhiteSpace(text[from])) from++;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;

        int significant = 0;
        for (int i = from; i < to && significant < 3; i++)
        {
            if (char.IsLetterOrDigit(text[i])) significant++;
        }

        if (significant >= 3) result.Add((from, to - from));
    }

    /// <summary>
    /// Removes the ties among the candidates ONE detector emits: two candidates of one detector at the same level with the same span length that overlap are equal on every
    /// arbitration key, and the shared resolver refuses such a tie (and the whole scan with it). Of two such candidates the one that starts first is kept as it is and the other
    /// keeps only the parts outside it (the blanks beside a part are trimmed; a part of fewer than three letters or digits is dropped); this repeats until no tie is left (a trimmed
    /// part is shorter). Candidates of different lengths are left as they are: the resolver keeps the longer one. Candidates that do not overlap are returned untouched.
    /// </summary>
    public static IReadOnlyList<DetectionCandidate> RemoveSameLevelTies(IReadOnlyList<DetectionCandidate> candidates, string text)
    {
        if (candidates.Count < 2) return candidates;
        var result = new List<DetectionCandidate>(candidates.Count);
        foreach (var level in candidates.GroupBy(c => c.RiskLevel))
        {
            var byStart = level.OrderBy(c => c.Span.Start).ThenByDescending(c => c.Span.Length).ToList();
            int i = 0;
            while (i < byStart.Count)
            {
                int j = i + 1;
                int reach = byStart[i].Span.End;
                while (j < byStart.Count && byStart[j].Span.Start < reach)
                {
                    reach = Math.Max(reach, byStart[j].Span.End);
                    j++;
                }

                if (j - i == 1)
                {
                    result.Add(byStart[i]);
                }
                else
                {
                    var cluster = byStart.GetRange(i, j - i);
                    bool changed = true;
                    while (changed)
                    {
                        changed = false;
                        for (int a = 0; a < cluster.Count && !changed; a++)
                        {
                            for (int b = 0; b < cluster.Count && !changed; b++)
                            {
                                if (a == b || cluster[a].Span.Length != cluster[b].Span.Length || !cluster[a].Span.OverlapsWith(cluster[b].Span)) continue;
                                if (cluster[a].Span.Start > cluster[b].Span.Start || (cluster[a].Span.Start == cluster[b].Span.Start && a > b)) continue;       // a is the one that stays
                                var loser = cluster[b];
                                cluster.RemoveAt(b);
                                var parts = new List<(int, int)>(2);
                                if (loser.Span.Start < cluster.ElementAtOrDefault(b < a ? a - 1 : a)!.Span.Start) { }
                                var keep = cluster[b < a ? a - 1 : a].Span;
                                if (loser.Span.Start < keep.Start) AddTrimmed(parts, text, loser.Span.Start, Math.Min(keep.Start, loser.Span.End));
                                if (loser.Span.End > keep.End) AddTrimmed(parts, text, Math.Max(keep.End, loser.Span.Start), loser.Span.End);
                                foreach (var (ps, pl) in parts) cluster.Add(loser with { Span = new RawSpan(ps, pl) });
                                changed = true;
                            }
                        }
                    }

                    result.AddRange(cluster);
                }

                i = j;
            }
        }

        return result;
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
