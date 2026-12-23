namespace Privon.Detection.Detectors;

/// <summary>
/// The lower-case particles that may stand inside a labelled name between two capitalised words ("Jane van der Berg", "Maria de la Cruz", "Hans von dem Busche"), as ONE list for every
/// country pack that reads names (United Kingdom, India, Canada, Australia; the U.S. pack reads words of any case). A pack puts it before a name word as
/// <c>(?:" + Alternation + "[ ])?</c>, so the particle belongs to the name only when a capitalised word follows it, and the rest of that pack's name rules (label, separator, stop words,
/// sentence end, initials) stay its own. The compound particles come first so that "van der" is never read as "van" followed by a word. Matched case-sensitively.
/// </summary>
public static class GlobalNameParticles
{
    /// <summary>The regular-expression alternation (a non-capturing group), without a trailing blank.</summary>
    public const string Alternation = "(?:van[ ]der|van[ ]den|van[ ]de|von[ ]der|von[ ]dem|der|den|de[ ]la|de|du|des|la|le|van|von|di|da)";

    private static readonly HashSet<string> Words = new(StringComparer.Ordinal) { "van", "von", "der", "den", "dem", "de", "la", "le", "du", "des", "di", "da" };

    /// <summary>
    /// Where a name ends once the particles that END it are dropped: a name is cut before the label of the next field ("Jane van der Address: ..."), and the particles read ahead of that word are not part of
    /// the name ("a replaced span is the value and nothing else"). <paramref name="end"/> is the end offset of the name read so far in <paramref name="value"/>; <paramref name="dropped"/> is the number of words removed.
    /// </summary>
    /// <summary>The upper-case label forms of a National Insurance number: they end a name that has already read a word (a person called Ni or Nino is still a name, and so is "Wei Ni").</summary>
    public static bool StartsNextField(string token, bool afterFirstWord, string text, int tokenEnd)
    {
        if (!afterFirstWord || (token != "NI" && token != "NINO")) return false;
        // 0.4.9: a no-break space (U+00A0, U+202F) is a blank here too, as it is between the words of a name.
        int i = tokenEnd;
        while (i < text.Length && IsBlank(text[i])) i++;
        if (i >= text.Length) return false;
        if (text[i] is ':' or '=') return true;                                   // "NI: ..."
        if (i + 2 < text.Length && char.IsAsciiLetter(text[i]) && char.IsAsciiLetter(text[i + 1]))   // a NINO-shaped value: two letters, then digits
        {
            int j = i + 2;
            if (j < text.Length && IsBlank(text[j])) j++;
            return j < text.Length && char.IsAsciiDigit(text[j]);
        }

        return false;
    }

    private static bool IsBlank(char c) => c is ' ' or '\u00A0' or '\u202F';

    /// <summary>True when every word of <paramref name="name"/> is a particle (nothing is left of a surname that began with particles once the words cut off at the end are dropped).</summary>
    public static bool AllParticles(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var word in name.Split([' ', '\u00A0'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Words.Contains(word)) return false;
        }

        return true;
    }

    public static int TrimTrailing(string value, int end, out int dropped)
    {
        ArgumentNullException.ThrowIfNull(value);
        dropped = 0;
        while (end > 0)
        {
            int sep = value.LastIndexOfAny([' ', '\u00A0'], end - 1);
            if (sep <= 0 || !Words.Contains(value[(sep + 1)..end])) break;
            end = sep;
            dropped++;
        }

        return end;
    }
}
