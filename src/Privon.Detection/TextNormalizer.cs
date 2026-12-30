using System.Text;

namespace Privon.Detection;

/// <summary>
/// Builds the detection-only NormalizedView from RawText. RawText itself is never modified
/// -- this only ever produces a *separate* normalized string plus an index map back to the
/// original positions. Scope is intentionally minimal for Phase 2A: fullwidth-digit folding
/// and zero-width character removal (the two behaviors detectors currently need). Broader
/// normalization (spacing collapse, etc.) is left to individual detector patterns for now.
/// </summary>
internal static class TextNormalizer
{
    public static (string Text, RawIndexMap Map) Normalize(string rawText)
    {
        var sb = new StringBuilder(rawText.Length);
        var map = new int[rawText.Length];
        int normalizedLength = 0;

        for (int i = 0; i < rawText.Length; i++)
        {
            char c = rawText[i];
            if (IsZeroWidth(c)) continue;

            sb.Append(FoldBlank(FoldFullwidthDigit(c)));
            map[normalizedLength] = i;
            normalizedLength++;
        }

        if (normalizedLength != map.Length)
        {
            Array.Resize(ref map, normalizedLength);
        }

        return (sb.ToString(), new RawIndexMap(map));
    }

    // Expressed as numeric code-point casts rather than character literals so no
    // invisible/ambiguous Unicode characters are embedded in the source file itself.
    private const char ZeroWidthSpace = (char)0x200B;
    private const char ZeroWidthNonJoiner = (char)0x200C;
    private const char ZeroWidthJoiner = (char)0x200D;
    private const char ZeroWidthNoBreakSpace = (char)0xFEFF; // BOM when it appears mid-text
    private const char SoftHyphen = (char)0x00AD;             // shown only where a line happens to break (0.6.1)
    private const char WordJoiner = (char)0x2060;             // forbids a line break, never shown (0.6.1)
    private const char FullwidthDigitZero = (char)0xFF10;
    private const char FullwidthDigitNine = (char)0xFF19;

    internal static bool IsZeroWidth(char c) =>
        c == ZeroWidthSpace || c == ZeroWidthNonJoiner || c == ZeroWidthJoiner || c == ZeroWidthNoBreakSpace;

    // PRIVON 0.6.1: a soft hyphen and a word joiner are not shown either, but they are NOT removed from the first reading: the text as written is read exactly as
    // before (they stand between two values there), and a further reading without them only adds what it finds (ZeroWidthReading).
    internal static bool IsInvisible(char c) => IsZeroWidth(c) || c == SoftHyphen || c == WordJoiner;

    internal static bool HasInvisible(string text)
    {
        foreach (char c in text)
        {
            if (IsInvisible(c)) return true;
        }

        return false;
    }

    internal static bool HasSoftHyphenOrWordJoiner(string text) => text.AsSpan().IndexOfAny(SoftHyphen, WordJoiner) >= 0;

    // PRIVON 0.4.9: a no-break space (U+00A0, U+2007 figure space, U+202F narrow) is a blank. Text copied from web pages and documents holds them, and a detector
    // that does not treat them as blanks leaves the value in the clear. One character for one character, so raw positions do not move.
    internal static char FoldBlank(char c) => c is (char)0x00A0 or (char)0x2007 or (char)0x202F ? ' ' : c;

    private static char FoldFullwidthDigit(char c) =>
        c >= FullwidthDigitZero && c <= FullwidthDigitNine ? (char)(c - FullwidthDigitZero + '0') : c;
}
