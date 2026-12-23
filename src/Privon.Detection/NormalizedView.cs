namespace Privon.Detection;

/// <summary>
/// A detection-only normalized rendering of RawText, paired with the RawIndexMap needed to
/// translate any match position back to the original text. RawText itself is untouched --
/// this is always a separate string built by TextNormalizer.
/// </summary>
public sealed class NormalizedView
{
    public string Text { get; }
    public RawIndexMap IndexMap { get; }

    /// <summary>
    /// The original, unmodified input string. Detectors that must recover the exact raw
    /// characters within a span -- e.g. Secret, where a zero-width character stripped by
    /// normalization might be a real credential character rather than noise -- slice this
    /// directly instead of using a detector's matched (normalized) text.
    /// </summary>
    public string RawText { get; }

    private string? _rawWithPlainBlanks;

    /// <summary>PRIVON 0.4.9 -- <see cref="RawText"/> with every no-break space read as an ordinary space, and nothing else changed: same length, same positions.
    /// For the detectors that read the raw text (the country packs).</summary>
    public string RawTextWithPlainBlanks => _rawWithPlainBlanks ??= string.Create(RawText.Length, RawText, static (span, raw) =>
    {
        for (int i = 0; i < raw.Length; i++) span[i] = TextNormalizer.FoldBlank(raw[i]);
    });

    private NormalizedView(string rawText, string text, RawIndexMap indexMap)
    {
        RawText = rawText;
        Text = text;
        IndexMap = indexMap;
    }

    public static NormalizedView Build(string rawText)
    {
        ArgumentNullException.ThrowIfNull(rawText);
        var (text, map) = TextNormalizer.Normalize(rawText);
        return new NormalizedView(rawText, text, map);
    }
}
