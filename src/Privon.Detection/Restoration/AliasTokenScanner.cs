namespace Privon.Detection.Restoration;

/// <summary>A token written in PRIVON's form: "[label N]" or "[label N-LLLLLL]", in any display language.</summary>
internal readonly record struct FoundToken(int Start, int Length, PiiType Type, int Number, string? Session);

internal static class AliasTokenScanner
{
    // a session or a copy can number past 99,999; nine digits still fit the number
    private const int MaxNumberDigits = 9;

    public static List<FoundToken> Scan(string text)
    {
        var found = new List<FoundToken>();
        for (int at = text.IndexOf('['); at >= 0; at = text.IndexOf('[', at + 1))
        {
            foreach (var (prefix, type) in LocalizedAliasTokenRenderer.LabelPrefixes)
            {
                if (!TryRead(text, at, prefix, out int length, out int number, out string? session)) continue;
                found.Add(new FoundToken(at, length, type, number, session));
                break;
            }
        }

        return found;
    }

    private static bool TryRead(string text, int at, string prefix, out int length, out int number, out string? session)
    {
        length = 0;
        number = 0;
        session = null;
        if (!text.AsSpan(at).StartsWith(prefix, StringComparison.Ordinal)) return false;

        int i = at + prefix.Length;
        int first = i;
        while (i < text.Length && i - first < MaxNumberDigits && text[i] is >= '0' and <= '9') number = number * 10 + (text[i++] - '0');
        if (i == first || text[first] == '0' || i >= text.Length) return false;

        if (text[i] == '-')
        {
            if (i + 1 + SessionLetters.Length >= text.Length || !SessionLetters.IsValid(text.AsSpan(i + 1, SessionLetters.Length))) return false;
            session = text.Substring(i + 1, SessionLetters.Length);
            i += 1 + SessionLetters.Length;
        }

        if (text[i] != ']') return false;
        length = i + 1 - at;
        return true;
    }
}
