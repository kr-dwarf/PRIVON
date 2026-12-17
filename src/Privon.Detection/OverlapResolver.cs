namespace Privon.Detection;

/// <summary>
/// Resolves overlapping candidates (possibly from different detectors) into a
/// non-overlapping final set.
///
/// Canonical precedence (fixed, not configurable per detector):
///   1. RiskLevel, highest first (Level3 always outranks Level2/Level1 regardless of span
///      length or confidence -- a long low-risk match must never bury a short Level3 match).
///   2. Confidence, highest first.
///   3. Span length, longest first.
/// Detector execution order may be optimized for performance, but it never affects this
/// final precedence -- resolution always re-sorts by the rule above before selecting.
/// Candidates equal on all three keys keep their input order (the sort is stable), and the result lists the accepted candidates in
/// the order they were accepted. The overlap check is near-linear in the number of candidates (0.4.4; it was a scan of every accepted
/// candidate for each candidate); the answer is exactly the same.
/// </summary>
public static class OverlapResolver
{
    public static IReadOnlyList<DetectionCandidate> Resolve(IReadOnlyList<DetectionCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Count <= 1) return candidates;

        var ordered = candidates
            .OrderByDescending(c => c.RiskLevel)
            .ThenByDescending(c => c.Confidence)
            .ThenByDescending(c => c.Span.Length)
            .ToList();

        // A span of no length (or a negative one) never occurs in a real scan; if one is present, the plain check below gives the exact previous answer.
        foreach (var c in ordered)
        {
            if (c.Span.Length <= 0 || c.Span.Start > int.MaxValue - c.Span.Length) return ResolveByScanning(ordered);
        }

        // Near-linear: every start and end is a coordinate; the stretch between two neighbouring coordinates is one cell. An accepted candidate marks its cells (they are never
        // marked twice, because accepted spans do not overlap, so the marking work over the whole run is at most the number of cells), and a candidate overlaps an accepted one
        // exactly when one of the cells it spans is marked -- one prefix-sum query. The candidates are still taken in the same order, and the accepted ones are returned in the
        // order they were accepted, so the result is exactly the previous one.
        var coordinates = new int[ordered.Count * 2];
        for (int i = 0; i < ordered.Count; i++)
        {
            coordinates[2 * i] = ordered[i].Span.Start;
            coordinates[2 * i + 1] = ordered[i].Span.End;
        }

        Array.Sort(coordinates);
        int distinct = 0;
        for (int i = 0; i < coordinates.Length; i++)
        {
            if (i == 0 || coordinates[i] != coordinates[i - 1]) coordinates[distinct++] = coordinates[i];
        }

        var marked = new int[distinct + 1];                         // a Fenwick tree over the cells (cell k lies between coordinate k and k + 1)
        var kept = new List<DetectionCandidate>(ordered.Count);
        foreach (var candidate in ordered)
        {
            int from = Array.BinarySearch(coordinates, 0, distinct, candidate.Span.Start);
            int to = Array.BinarySearch(coordinates, 0, distinct, candidate.Span.End);
            if (Prefix(marked, to) - Prefix(marked, from) != 0) continue;       // a cell of this candidate is already taken: it overlaps an accepted one

            for (int cell = from; cell < to; cell++) Mark(marked, cell);
            kept.Add(candidate);
        }

        return kept;
    }

    private static IReadOnlyList<DetectionCandidate> ResolveByScanning(List<DetectionCandidate> ordered)
    {
        var accepted = new List<DetectionCandidate>(ordered.Count);
        foreach (var candidate in ordered)
        {
            bool overlaps = accepted.Any(a => a.Span.OverlapsWith(candidate.Span));
            if (!overlaps) accepted.Add(candidate);
        }

        return accepted;
    }

    private static void Mark(int[] tree, int cell)
    {
        for (int i = cell + 1; i < tree.Length; i += i & -i) tree[i]++;
    }

    /// <summary>The number of marked cells before cell <paramref name="count"/> (cells 0 .. count - 1).</summary>
    private static int Prefix(int[] tree, int count)
    {
        int sum = 0;
        for (int i = count; i > 0; i -= i & -i) sum += tree[i];
        return sum;
    }
}
