namespace Privon.Detection;

/// <summary>
/// D3B0-A A.9 §11.3 -- R2 overlap graph and connected components.
///
/// <c>overlaps(a, b) = a.Start &lt; b.Start + b.Length AND b.Start &lt; a.Start + a.Length</c>.
/// ADJACENCY IS NOT OVERLAP. A component is a connected component of the reflexive-transitive
/// closure of overlaps; components are pairwise independent.
///
/// Because <c>overlaps</c> is NOT transitive, one component may yield SEVERAL survivors -- a
/// component is not winner-take-all (§11.5).
/// </summary>
internal static class OverlapComponentBuilder
{
    public static bool Overlaps(RawSpan a, RawSpan b) =>
        a.Start < b.Start + b.Length && b.Start < a.Start + a.Length;

    /// <summary>
    /// Returns component membership as an index list per component: the components ordered by their smallest member index, and each component's indexes ascending. A component
    /// is a connected component of the overlap graph, which is order-invariant. 0.4.4: found by one sweep in start order (a candidate belongs to the group of the ones before it
    /// exactly when it starts before the group's greatest end), instead of comparing every pair of candidates; the spans are validated to have a positive length before this
    /// is called (R0), which the sweep relies on.
    /// </summary>
    public static IReadOnlyList<List<int>> Build(IReadOnlyList<DetectionCandidate> candidates)
    {
        int n = candidates.Count;
        var byStart = new int[n];
        for (int i = 0; i < n; i++) byStart[i] = i;
        Array.Sort(byStart, (x, y) =>
        {
            int c = candidates[x].Span.Start.CompareTo(candidates[y].Span.Start);
            return c != 0 ? c : x.CompareTo(y);
        });

        var group = new int[n];                                     // the group number of each candidate, by the order its group starts in the sweep
        int groups = 0;
        long reach = long.MinValue;
        foreach (int i in byStart)
        {
            var span = candidates[i].Span;
            if (span.Start >= reach) groups++;                      // starts at or after the greatest end so far: a new group (adjacency is not overlap)
            group[i] = groups - 1;
            reach = Math.Max(reach, (long)span.Start + span.Length);
        }

        // Order the groups by their smallest member index, the members ascending.
        var lists = new List<int>?[groups];
        var order = new List<List<int>>(groups);
        for (int i = 0; i < n; i++)
        {
            var list = lists[group[i]];
            if (list is null)
            {
                lists[group[i]] = list = [];
                order.Add(list);
            }

            list.Add(i);
        }

        return order;
    }
}
