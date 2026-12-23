namespace Privon.Detection.Restoration;

/// <summary>
/// Fits the Korean particle that follows a restored value to the value's last sound (docs/restoration.md §5). Only when the value ends in a Hangul syllable or a digit,
/// and only when what follows the particle cannot make it part of another word; everything else stays exactly as written.
/// </summary>
public static class KoreanParticle
{
    private static readonly string[] Plain = [];
    private static readonly string[] AfterRo = ["부터", "서", "써", "는", "도", "만", "의"];
    private static readonly string[] AfterGwa = ["의", "는", "도"];
    private static readonly string[] AfterRa = ["는", "고", "서", "며"];

    // (form after a final consonant, form after a vowel, endings that may follow directly). Longer forms first.
    private static readonly (string Closed, string Open, string[] Tails)[] Particles =
    [
        ("이에요", "예요", Plain),
        ("이랑", "랑", Plain),
        ("으로", "로", AfterRo),
        ("이나", "나", Plain),
        ("이라", "라", AfterRa),
        ("이", "가", Plain),
        ("은", "는", Plain),
        ("을", "를", Plain),
        ("과", "와", AfterGwa),
        ("아", "야", Plain),
    ];

    private enum Final { Unknown, None, Rieul, Other }

    public static string Fit(string value, string following)
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(following);

        var final = FinalOf(value);
        if (final == Final.Unknown) return following;

        foreach (var (closed, open, tails) in Particles)
        {
            var written = following.StartsWith(closed, StringComparison.Ordinal) ? closed
                : following.StartsWith(open, StringComparison.Ordinal) ? open
                : null;
            if (written is null || !EndsTheWord(following, written.Length, tails)) continue;

            // "로" also follows ㄹ.
            bool useClosed = closed == "으로" ? final == Final.Other : final != Final.None;
            return (useClosed ? closed : open) + following[written.Length..];
        }

        return following;
    }

    private static bool EndsTheWord(string text, int at, string[] tails)
    {
        if (at >= text.Length || !IsSyllable(text[at])) return true;
        foreach (var tail in tails)
        {
            if (string.CompareOrdinal(text, at, tail, 0, tail.Length) == 0 && (at + tail.Length >= text.Length || !IsSyllable(text[at + tail.Length]))) return true;
        }

        return false;
    }

    private static bool IsSyllable(char c) => c is >= '가' and <= '힣';

    private static Final FinalOf(string value)
    {
        if (value.Length == 0) return Final.Unknown;
        char last = value[^1];
        if (IsSyllable(last))
        {
            int jongseong = (last - '가') % 28;
            return jongseong == 0 ? Final.None : jongseong == 8 ? Final.Rieul : Final.Other;
        }

        // Digits are read one by one: 영 일 이 삼 사 오 육 칠 팔 구.
        return last switch
        {
            '1' or '7' or '8' => Final.Rieul,
            '0' or '3' or '6' => Final.Other,
            '2' or '4' or '5' or '9' => Final.None,
            _ => Final.Unknown,
        };
    }
}
