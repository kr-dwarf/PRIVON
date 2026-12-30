using Privon.Core;

namespace Privon.Detection;

/// <summary>
/// PRIVON 0.4.9 -- a zero-width character is not part of what the user reads, so a text that holds one is also scanned without them. The two complete results are put
/// together here (0.6.1: a text with a soft hyphen or a word joiner is read once more without any invisible character, on top of that), after every stage of the scan. The text as written has priority: removing a character can glue a value to what follows it, so none of its findings is
/// ever weakened or lost. The other reading adds what it alone finds, and takes the place of written findings only when it holds all of them and is at least as strong.
/// The candidates returned never overlap. A text without zero-width characters is scanned once, exactly as before.
/// </summary>
internal static class ZeroWidthReading
{
    public static DetectionResult Complete(string rawText, DetectionResult asWritten, Func<string, DetectionResult> scan, Func<char, bool> removed)
    {
        var kept = new List<int>(rawText.Length);
        for (int i = 0; i < rawText.Length; i++)
        {
            if (!removed(rawText[i])) kept.Add(i);
        }

        if (kept.Count == rawText.Length || kept.Count == 0) return asWritten;

        string text = string.Create(kept.Count, (rawText, kept), static (span, state) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = state.rawText[state.kept[i]];
        });
        var map = new RawIndexMap([.. kept]);

        var result = new List<DetectionCandidate?>();
        var owner = new int[rawText.Length];
        Array.Fill(owner, -1);
        foreach (var written in asWritten.Candidates) Add(result, owner, written);

        // Each candidate of the other reading is first moved back to the positions of the original text.
        foreach (var candidate in scan(text).Candidates)
        {
            Merge(rawText, candidate with { Span = map.ToRawSpan(candidate.Span.Start, candidate.Span.Length) }, result, owner, removed);
        }

        return new DetectionResult(Sorted(result));
    }

    /// <summary>
    /// <paramref name="written"/> with <paramref name="found"/> added under the same rule as the second reading: nothing that is already there is lost or weakened.
    /// </summary>
    public static IReadOnlyList<DetectionCandidate> AddUncovered(
        string rawText, IReadOnlyList<DetectionCandidate> written, IEnumerable<DetectionCandidate> found, Func<char, bool> removed)
    {
        var result = new List<DetectionCandidate?>();
        var owner = new int[rawText.Length];
        Array.Fill(owner, -1);
        foreach (var candidate in written) Add(result, owner, candidate);
        foreach (var candidate in found) Merge(rawText, candidate, result, owner, removed);
        return Sorted(result);
    }

    private static IReadOnlyList<DetectionCandidate> Sorted(List<DetectionCandidate?> result) =>
        result.OfType<DetectionCandidate>().OrderBy(c => c.Span.Start).ToList().AsReadOnly();

    private static void Add(List<DetectionCandidate?> result, int[] owner, DetectionCandidate candidate)
    {
        owner.AsSpan(candidate.Span.Start, candidate.Span.Length).Fill(result.Count);
        result.Add(candidate);
    }

    // "At least as strong" under every setting the user can choose: Level 3 is always protected; below it a category can be switched off, so the category must be
    // the same, and neither the level nor the confidence may be lower.
    private static bool AtLeast(DetectionCandidate candidate, DetectionCandidate other) =>
        candidate.RiskLevel == RiskLevel.Level3
        || (candidate.PiiType == other.PiiType && candidate.RiskLevel >= other.RiskLevel && candidate.Confidence >= other.Confidence);

    private static void Merge(string rawText, DetectionCandidate found, List<DetectionCandidate?> result, int[] owner, Func<char, bool> removed)
    {
        var span = found.Span;
        bool replaces = true;
        for (int i = span.Start; i < span.End; i++)
        {
            if (owner[i] < 0) continue;
            var other = result[owner[i]]!;
            if (other.Span.Start < span.Start || other.Span.End > span.End || !AtLeast(found, other)) replaces = false;
        }

        // Nothing is there, or everything it meets lies inside it and is no stronger.
        if (replaces)
        {
            for (int i = span.Start; i < span.End; i++)
            {
                if (owner[i] >= 0) result[owner[i]] = null;
            }

            Add(result, owner, found);
            return;
        }

        // What is there stays; add what would otherwise be left in the clear.
        int at = span.Start;
        while (at < span.End)
        {
            if (owner[at] >= 0)
            {
                at++;
                continue;
            }

            int end = at;
            while (end < span.End && owner[end] < 0) end++;

            int from = at, to = end;
            while (from < to && !IsVisible(rawText[from], removed)) from++;
            while (to > from && !IsVisible(rawText[to - 1], removed)) to--;

            string piece = string.Concat(rawText[from..to].Where(c => !removed(c)));
            if (piece.Any(char.IsLetterOrDigit))
            {
                Add(result, owner, found with
                {
                    Span = new RawSpan(from, to - from),
                    Canonical = new CanonicalValue(found.PiiType, piece),
                    AliasIdentity = null,
                });
            }

            at = end;
        }
    }

    private static bool IsVisible(char c, Func<char, bool> removed) => !char.IsWhiteSpace(c) && !removed(c);
}
