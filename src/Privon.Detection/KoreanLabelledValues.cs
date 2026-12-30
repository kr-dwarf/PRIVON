namespace Privon.Detection;

/// <summary>
/// PRIVON 0.6.1 (B4) -- the Korean names and addresses read behind a label are added after EVERY other value of the text has been decided, all readings included
/// (see ZeroWidthReading). They only ever add: whatever a label stands in front of, no other value is shortened, weakened or left in part. Where one overlaps a decided
/// value, only the characters that value leaves uncovered are added. (An address that swallowed the first digits of a phone number would otherwise win the overlap
/// and leave the rest of the number in clear.)
/// </summary>
internal static class KoreanLabelledValues
{
    public static bool Is(DetectionCandidate candidate) => candidate.DetectorId.HasValue && candidate.DetectorId.Value is "kr.name" or "kr.address";

    /// <summary>The labelled values of one reading: through the same context stage as the other values, and free of overlaps among themselves.</summary>
    public static DetectionResult OfOneReading(NormalizedView view, IReadOnlyList<DetectionCandidate> labelled) => new(labelled.Count == 0
        ? labelled
        : ZeroWidthReading.AddUncovered(
            view.RawText, [], ContextRiskAdjuster.Adjust(view, labelled).OrderByDescending(c => c.RiskLevel).ThenByDescending(c => c.Span.Length), TextNormalizer.IsInvisible));

    /// <summary>The finished result: <paramref name="decided"/> unchanged when there is nothing labelled.</summary>
    public static DetectionResult Add(string rawText, DetectionResult decided, DetectionResult labelled) => labelled.Candidates.Count == 0
        ? decided
        : new(ZeroWidthReading.AddUncovered(rawText, decided.Candidates, labelled.Candidates.OrderBy(c => c.Span.Start), TextNormalizer.IsInvisible));
}
