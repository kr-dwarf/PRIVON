namespace Privon.Detection;

/// <summary>
/// PRIVON 0.4.9 -- a zero-width character is not part of what the user reads, so a text that holds one is also scanned without them. The two complete results are put
/// together here, after every stage of the scan: what the text as written protects is never given up (removing a character can glue a value to what follows it), and
/// the candidates returned never overlap. A text without zero-width characters is scanned once, exactly as before.
/// </summary>
internal static class ZeroWidthReading
{
    public static DetectionResult Complete(string rawText, DetectionResult asWritten, Func<string, DetectionResult> scan)
    {
        var kept = new List<int>(rawText.Length);
        for (int i = 0; i < rawText.Length; i++)
        {
            if (!TextNormalizer.IsZeroWidth(rawText[i])) kept.Add(i);
        }

        if (kept.Count == rawText.Length || kept.Count == 0) return asWritten;

        string text = string.Create(kept.Count, (rawText, kept), static (span, state) =>
        {
            for (int i = 0; i < span.Length; i++) span[i] = state.rawText[state.kept[i]];
        });
        var map = new RawIndexMap([.. kept]);

        // The reading without the invisible characters comes first; each candidate is moved back to the positions of the original text.
        var result = new List<DetectionCandidate?>();
        var owner = new int[rawText.Length];
        Array.Fill(owner, -1);
        foreach (var candidate in scan(text).Candidates)
        {
            var moved = candidate with { Span = map.ToRawSpan(candidate.Span.Start, candidate.Span.Length) };
            owner.AsSpan(moved.Span.Start, moved.Span.Length).Fill(result.Count);
            result.Add(moved);
        }

        foreach (var written in asWritten.Candidates) Merge(rawText, written, result, owner);

        return new DetectionResult(result.OfType<DetectionCandidate>().OrderBy(c => c.Span.Start).ToList().AsReadOnly());
    }

    private static void Merge(string rawText, DetectionCandidate written, List<DetectionCandidate?> result, int[] owner)
    {
        var span = written.Span;
        bool covered = true, replaceable = true;
        for (int i = span.Start; i < span.End; i++)
        {
            if (owner[i] < 0)
            {
                if (IsVisible(rawText[i])) covered = false;
                continue;
            }

            var other = result[owner[i]]!;
            if (other.RiskLevel < written.RiskLevel) covered = false;
            if (other.Span.Start < span.Start || other.Span.End > span.End || other.RiskLevel > written.RiskLevel) replaceable = false;
        }

        if (covered) return;

        // Everything it overlaps lies inside it: the written text's candidate replaces them.
        if (replaceable)
        {
            for (int i = span.Start; i < span.End; i++)
            {
                if (owner[i] >= 0) result[owner[i]] = null;
                owner[i] = result.Count;
            }

            result.Add(written);
            return;
        }

        // Another candidate sticks out of it: keep that one and add what would otherwise be left in the clear.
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
            while (from < to && !IsVisible(rawText[from])) from++;
            while (to > from && !IsVisible(rawText[to - 1])) to--;

            string piece = string.Concat(rawText[from..to].Where(c => !TextNormalizer.IsZeroWidth(c)));
            if (piece.Any(char.IsLetterOrDigit))
            {
                owner.AsSpan(from, to - from).Fill(result.Count);
                result.Add(written with
                {
                    Span = new RawSpan(from, to - from),
                    Canonical = new CanonicalValue(written.PiiType, piece),
                    AliasIdentity = null,
                });
            }

            at = end;
        }
    }

    private static bool IsVisible(char c) => !char.IsWhiteSpace(c) && !TextNormalizer.IsZeroWidth(c);
}
