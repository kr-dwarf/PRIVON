using Privon.Core;
using Privon.Detection.Detectors;
using Privon.Detection.Scope;

namespace Privon.Detection;

/// <summary>
/// PRIVON 0.4.7 (COMMON-WP01). The ONE rule for a value of a country pack that overlaps an e-mail address, applied to the resolved winners of every pipeline that runs country packs:
///
///   * a LEVEL 3 value keeps its level and covers the WHOLE address (the value together with every address that overlaps it): the e-mail category, a trusted target or a user exception can
///     then never leave part of the address next to a protected identifier ("SSN [SSN1]@mail.test"). Two Level 3 values of one address (of one pack or of two) become ONE candidate over the
///     union, with the identity of the first; a lower winner inside the union is covered, one that reaches out of it keeps the part outside;
///   * a value below Level 3 that only PARTLY overlaps an address keeps its place, and a part of the address that NO winner covers (it was taken by the value of another pack, or its own
///     pack did not cut it) becomes an e-mail candidate of its own, so it follows the e-mail category: replaced when e-mail is on, left when it is off. This is the rule the India, Brazil,
///     Canada and Australia packs already applied inside their own detectors; here it also holds where the values of TWO packs are glued into one address ("Pune 411001@a.in.Rua das ...").
///
/// Nothing else changes. Text outside the values and the addresses is untouched; an address no country-pack value touches is the e-mail category's as before; winners of the Global detectors
/// (phone, card, resident number ...) are never widened and never removed unless a Level 3 value of a country pack covers them. A pipeline without a country-pack winner returns its winners
/// unchanged and does not even run the address scan. The step is idempotent: a value that already covers its address (the packs above do) is returned as it is.
///
/// The shared <see cref="CandidateResolver"/> is not touched: this runs after it, and its output is, like the resolver's, free of overlaps.
/// </summary>
internal static class CountryPackEmailCompletion
{
    public static IReadOnlyList<DetectionCandidate> Apply(
        DetectionContext context, IReadOnlyList<DetectionCandidate> winners, IReadOnlyList<SuppressedCandidate> suppressed)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(suppressed);

        bool anyValue = false;
        foreach (var w in winners)
        {
            if (IsCountryValue(w)) { anyValue = true; break; }
        }

        // D2b: a Level 3 value of a country pack that lost an overlap counts too (a Global Level 3 winner may have to cover the address it sat in).
        if (!anyValue)
        {
            foreach (var s in suppressed)
            {
                if (s.Candidate.RiskLevel == RiskLevel.Level3 && IsCountryValue(s.Candidate)) { anyValue = true; break; }
            }
        }

        if (!anyValue) return winners;
        var addresses = GlobalEmailAddressSpans.Addresses(context);
        if (addresses.Count == 0) return winners;

        var sorted = new DetectionCandidate[winners.Count];
        for (int i = 0; i < sorted.Length; i++) sorted[i] = winners[i];
        Array.Sort(sorted, ByPosition);

        // ---- 1. Level 3 values of a country pack and the addresses they overlap, merged into the ranges that are covered whole.
        // D2b: a Level 3 winner of a Global detector (a resident number, a card) is a seed too when a Level 3 value of a country pack LOST to it inside an address it overlaps: the lost value and the
        // rest of that address would otherwise stay in clear next to it. The lost value's own range joins the cover.
        var lost = LostCountryLevel3(suppressed);
        var seeds = new HashSet<DetectionCandidate>(ReferenceEqualityComparer.Instance);
        var raw = new List<(int From, int To)>();
        foreach (var w in sorted)
        {
            if (w.RiskLevel != RiskLevel.Level3) continue;
            bool country = IsCountryValue(w);
            int from = w.Span.Start, to = w.Span.End;
            bool lostInside = false;
            foreach (int a in OverlappingAddresses(addresses, w.Span.Start, w.Span.End))
            {
                from = Math.Min(from, addresses[a].Span.Start);
                to = Math.Max(to, addresses[a].Span.End);
                if (!country)
                {
                    foreach (var (ls, le) in lost.Overlapping(addresses[a].Span.Start, addresses[a].Span.End))
                    {
                        lostInside = true;
                        from = Math.Min(from, ls);
                        to = Math.Max(to, le);
                    }
                }
            }

            if (!country && !lostInside) continue;
            if (!country) seeds.Add(w);
            raw.Add((from, to));
        }

        var covers = new List<(int From, int To)>(raw.Count);
        raw.Sort(static (x, y) => x.From != y.From ? x.From.CompareTo(y.From) : x.To.CompareTo(y.To));
        foreach (var (from, to) in raw)
        {
            if (covers.Count > 0 && from < covers[^1].To) covers[^1] = (covers[^1].From, Math.Max(covers[^1].To, to));
            else covers.Add((from, to));
        }

        string text = context.View.RawText;
        var after = new List<DetectionCandidate>(sorted.Length + 4);
        bool changed = false;

        // The winners: a cover replaces the Level 3 values of a country pack inside it and covers the other winners there; a winner that reaches out of a cover keeps the part outside.
        int next = 0;                                                         // the first cover that can still overlap the current winner
        var identities = new DetectionCandidate?[covers.Count];
        foreach (var w in sorted)
        {
            while (next < covers.Count && covers[next].To <= w.Span.Start) next++;
            int c = next < covers.Count && covers[next].From < w.Span.End ? next : -1;
            if (c < 0)
            {
                after.Add(w);
                continue;
            }

            changed = true;
            if (w.RiskLevel == RiskLevel.Level3 && (IsCountryValue(w) || seeds.Contains(w)))
            {
                identities[c] ??= w;                                          // the first (leftmost) value gives the identity of the cover
                continue;
            }

            var (cFrom, cTo) = covers[c];
            if (w.Span.Start < cFrom) AddPart(after, w, text, w.Span.Start, cFrom);
            if (w.Span.End > cTo) AddPart(after, w, text, cTo, w.Span.End);
        }

        for (int c = 0; c < covers.Count; c++)
        {
            if (identities[c] is not { } identity) continue;
            if (identity.Span.Start == covers[c].From && identity.Span.End == covers[c].To) after.Add(identity);
            else after.Add(identity with { Span = new RawSpan(covers[c].From, covers[c].To - covers[c].From) });
        }

        // ---- 2. Below Level 3: the part of an address that no winner covers while a country-pack value touches it is an e-mail candidate of its own.
        after.Sort(ByPosition);
        var remainders = Remainders(addresses, after, text);
        if (remainders.Count == 0 && !changed) return winners;

        after.AddRange(remainders);
        after.Sort(ByPosition);
        return after;
    }

    /// <summary>The ranges of the Level 3 values of country packs that the shared resolver suppressed (they lost an overlap to another candidate), searchable by overlap.</summary>
    private sealed class LostRanges
    {
        private readonly int[] _starts;
        private readonly int[] _ends;
        private readonly int[] _maxEnd;

        public LostRanges(IEnumerable<(int Start, int End)> ranges)
        {
            var sorted = ranges.OrderBy(r => r.Start).ToArray();
            _starts = new int[sorted.Length];
            _ends = new int[sorted.Length];
            _maxEnd = new int[sorted.Length];
            int running = 0;
            for (int i = 0; i < sorted.Length; i++)
            {
                _starts[i] = sorted[i].Start;
                _ends[i] = sorted[i].End;
                running = Math.Max(running, sorted[i].End);
                _maxEnd[i] = running;
            }
        }

        public IEnumerable<(int Start, int End)> Overlapping(int start, int end)
        {
            if (_starts.Length == 0) yield break;
            for (int i = FirstIndexAbove(_maxEnd, start); i < _starts.Length && _starts[i] < end; i++)
            {
                if (_ends[i] > start) yield return (_starts[i], _ends[i]);
            }
        }
    }

    private static LostRanges LostCountryLevel3(IReadOnlyList<SuppressedCandidate> suppressed)
    {
        var ranges = new List<(int, int)>();
        foreach (var s in suppressed)
        {
            if (s.Candidate.RiskLevel == RiskLevel.Level3 && IsCountryValue(s.Candidate)) ranges.Add((s.Candidate.Span.Start, s.Candidate.Span.End));
        }

        return new LostRanges(ranges);
    }

    private static int ByPosition(DetectionCandidate a, DetectionCandidate b) =>
        a.Span.Start != b.Span.Start ? a.Span.Start.CompareTo(b.Span.Start) : a.Span.Length.CompareTo(b.Span.Length);

    private static List<DetectionCandidate> Remainders(IReadOnlyList<DetectionCandidate> addresses, List<DetectionCandidate> winners, string text)
    {
        // The winners do not overlap one another, so their ends are in position order as well.
        var ends = new int[winners.Count];
        for (int i = 0; i < ends.Length; i++) ends[i] = winners[i].Span.End;

        var remainders = new List<DetectionCandidate>();
        foreach (var address in addresses)
        {
            int s = address.Span.Start, t = address.Span.End;
            int first = FirstIndexAbove(ends, s);
            bool touchedByValue = false;
            List<(int From, int To)>? gaps = null;
            int cursor = s;
            for (int i = first; i < winners.Count && winners[i].Span.Start < t; i++)
            {
                if (IsCountryValue(winners[i])) touchedByValue = true;
                if (winners[i].Span.Start > cursor) (gaps ??= []).Add((cursor, winners[i].Span.Start));
                cursor = Math.Max(cursor, winners[i].Span.End);
            }

            if (!touchedByValue) continue;                                    // an address no country-pack value touches is the e-mail category's, as before
            if (cursor < t) (gaps ??= []).Add((cursor, t));
            if (gaps is null) continue;
            foreach (var (from, to) in gaps)
            {
                if (Trim(text, from, to) is not var (start, length)) continue;
                remainders.Add(address with
                {
                    Span = new RawSpan(start, length),
                    Canonical = new CanonicalValue(PiiType.Email, Sanitize(text.Substring(start, length))),
                });
            }
        }

        return remainders;
    }

    /// <summary>True for a candidate of a detector that a country pack owns, other than an e-mail candidate (an e-mail remainder a pack emitted is the address's, not a value).</summary>
    private static bool IsCountryValue(DetectionCandidate c) =>
        c.PiiType != PiiType.Email && c.DetectorId.HasValue && DetectorCountryOwnership.TryGetOwner(c.DetectorId, out _);

    private static IEnumerable<int> OverlappingAddresses(IReadOnlyList<DetectionCandidate> addresses, int from, int to)
    {
        // The addresses do not overlap one another, so their ends are in position order as well.
        int lo = 0, hi = addresses.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (addresses[mid].Span.End > from) hi = mid;
            else lo = mid + 1;
        }

        for (int i = lo; i < addresses.Count && addresses[i].Span.Start < to; i++) yield return i;
    }

    private static void AddPart(List<DetectionCandidate> result, DetectionCandidate w, string text, int from, int to)
    {
        if (Trim(text, from, to) is var (start, length)) result.Add(w with { Span = new RawSpan(start, length) });
    }

    /// <summary>The range without the blanks beside it, or null when fewer than three letters or digits are left (that is not a value of its own; the rule the packs use for the rest of an address).</summary>
    private static (int Start, int Length)? Trim(string text, int from, int to)
    {
        while (from < to && char.IsWhiteSpace(text[from])) from++;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;
        int significant = 0;
        for (int i = from; i < to && significant < 3; i++)
        {
            if (char.IsLetterOrDigit(text[i])) significant++;
        }

        return significant >= 3 ? (from, to - from) : null;
    }

    /// <summary>The text as a valid scalar sequence (an unpaired surrogate becomes U+FFFD): an invalid one would fail the whole scan in the shared resolver, as in every pack.</summary>
    private static string Sanitize(string value)
    {
        System.Text.StringBuilder? sb = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                sb?.Append(c).Append(value[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(c))
            {
                sb ??= new System.Text.StringBuilder(value.Length).Append(value, 0, i);
                sb.Append('\uFFFD');
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString() ?? value;
    }

    /// <summary>The first index whose value is above <paramref name="limit"/> along a non-decreasing array, or the length.</summary>
    private static int FirstIndexAbove(int[] values, int limit)
    {
        int lo = 0, hi = values.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (values[mid] > limit) hi = mid;
            else lo = mid + 1;
        }

        return lo;
    }
}
