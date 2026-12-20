using Privon.Core;
using Privon.Detection.Detectors;
using Privon.Detection.Scope;

namespace Privon.Detection;

/// <summary>
/// PRIVON 0.4.7 (COMMON-WP01, decision D2). The India, Brazil, Canada and Australia detectors cut their own values below Level 3 where an e-mail address overlaps them (a value that only partly
/// overlaps an address stays WHOLE, widened over a longer address so that it wins; one wholly inside an address is left to the address; the part of the address outside a value becomes an e-mail
/// candidate). The U.S. and U.K. detectors never did, so a U.K. phone number that reached into a longer address (<c>Tel: 020 7946 0123@mail.test</c>) lost to the address in the shared resolver and
/// its first digits stayed in clear. This runs BEFORE the resolver, on the candidates of the U.S. and U.K. detectors below Level 3 only, with the very planner those packs use
/// (<see cref="GlobalEmailAddressSpans.PlanBelowLevel3"/>), so the rule is the same for every pack and the e-mail category setting still decides the part of an address outside a value.
/// Level 3 values (covered by <see cref="CountryPackEmailCompletion"/>), the other packs' candidates (they cut their own) and every Global candidate pass through untouched. A scan with no address, or
/// with no such candidate, returns its candidates unchanged.
/// </summary>
internal static class CountryPackBelowLevel3Cover
{
    public static List<DetectionCandidate> Apply(DetectionContext context, List<DetectionCandidate> collected)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(collected);

        Dictionary<string, List<int>>? byDetector = null;
        for (int i = 0; i < collected.Count; i++)
        {
            var c = collected[i];
            if (c.RiskLevel == RiskLevel.Level3 || c.PiiType == PiiType.Email || !c.DetectorId.HasValue) continue;
            if (!DetectorCountryOwnership.TryGetOwner(c.DetectorId, out var owner) || owner is not (CountryPack.UnitedStates or CountryPack.UnitedKingdom)) continue;
            ((byDetector ??= new(StringComparer.Ordinal)).TryGetValue(c.DetectorId.Value, out var list) ? list : byDetector[c.DetectorId.Value] = []).Add(i);
        }

        if (byDetector is null || GlobalEmailAddressSpans.Addresses(context).Count == 0) return collected;

        // A value whose range (the value and the addresses that overlap it) also holds a candidate of a GLOBAL detector (a phone number, a card ...) is left as it is: the shared resolver weighs
        // such a mixed group with its legacy rules, and widening a value over it could make the value lose to the Global candidate and leave the rest of the address in clear (review, Opus).
        var foreign = ForeignRanges(collected);
        foreach (var list in byDetector.Values)
        {
            list.RemoveAll(i => HoldsForeign(context, collected[i], foreign));
        }

        string text = context.View.RawText;
        var replaced = new HashSet<int>();
        var added = new List<DetectionCandidate>();
        foreach (var (_, indexes) in byDetector)
        {
            if (indexes.Count == 0) continue;
            var hits = indexes.Select(i => (collected[i].Span.Start, collected[i].Span.Length, collected[i].RiskLevel)).ToList();
            var first = collected[indexes[0]];
            var pieces = GlobalEmailAddressSpans.PlanBelowLevel3(context, hits, first.ResolutionRank);
            bool unchanged = pieces.Count == indexes.Count;
            if (unchanged)
            {
                for (int k = 0; k < pieces.Count; k++)
                {
                    var p = pieces[k];
                    var o = collected[indexes[p.HitIndex]];
                    if (p.Kind != GlobalEmailAddressSpans.PieceKind.Value || p.Start != o.Span.Start || p.Length != o.Span.Length) { unchanged = false; break; }
                }
            }

            if (unchanged) continue;                                              // no address touches a value of this detector: nothing to do

            var made = new List<DetectionCandidate>(pieces.Count);
            foreach (var piece in pieces)
            {
                var origin = collected[indexes[piece.HitIndex]];
                made.Add(piece.Kind == GlobalEmailAddressSpans.PieceKind.Value
                    ? origin with { Span = new RawSpan(piece.Start, piece.Length) }
                    : new DetectionCandidate(PiiType.Email, new RawSpan(piece.Start, piece.Length), RiskLevel.Level2, origin.Confidence,
                        new CanonicalValue(PiiType.Email, Sanitize(text.Substring(piece.Start, piece.Length))), origin.DetectorName,
                        DetectorId: origin.DetectorId, Evidence: origin.Evidence, ResolutionRank: origin.ResolutionRank));
            }

            foreach (int i in indexes) replaced.Add(i);
            // None of this detector's candidates may tie with another of its own (the shared resolver refuses such a tie and the whole scan with it).
            added.AddRange(GlobalEmailAddressSpans.RemoveSameLevelTies(made, text));
        }

        if (replaced.Count == 0) return collected;
        var result = new List<DetectionCandidate>(collected.Count + added.Count);
        for (int i = 0; i < collected.Count; i++)
        {
            if (!replaced.Contains(i)) result.Add(collected[i]);
        }

        result.AddRange(added);
        return result;
    }

    private sealed class Ranges(int[] starts, int[] ends, int[] maxEnd)
    {
        public bool Overlaps(int start, int end)
        {
            int lo = 0, hi = starts.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                if (maxEnd[mid] > start) hi = mid;
                else lo = mid + 1;
            }

            for (int i = lo; i < starts.Length && starts[i] < end; i++)
            {
                if (ends[i] > start) return true;
            }

            return false;
        }
    }

    private static Ranges ForeignRanges(List<DetectionCandidate> collected)
    {
        var spans = new List<(int Start, int End)>();
        foreach (var c in collected)
        {
            if (c.PiiType == PiiType.Email) continue;
            if (c.DetectorId.HasValue && DetectorCountryOwnership.TryGetOwner(c.DetectorId, out _)) continue;
            spans.Add((c.Span.Start, c.Span.End));
        }

        spans.Sort(static (a, b) => a.Start.CompareTo(b.Start));
        var starts = new int[spans.Count];
        var ends = new int[spans.Count];
        var maxEnd = new int[spans.Count];
        int running = 0;
        for (int i = 0; i < spans.Count; i++)
        {
            starts[i] = spans[i].Start;
            ends[i] = spans[i].End;
            running = Math.Max(running, spans[i].End);
            maxEnd[i] = running;
        }

        return new Ranges(starts, ends, maxEnd);
    }

    private static bool HoldsForeign(DetectionContext context, DetectionCandidate value, Ranges foreign)
    {
        int from = value.Span.Start, to = value.Span.End;
        var addresses = GlobalEmailAddressSpans.Overlapping(context, from, to);
        if (addresses.Count == 0) return false;
        foreach (var (s, e) in addresses)
        {
            from = Math.Min(from, s);
            to = Math.Max(to, e);
        }

        return foreign.Overlaps(from, to);
    }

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
}
