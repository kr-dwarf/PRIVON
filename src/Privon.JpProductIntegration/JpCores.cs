using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;

namespace Privon.JpProductIntegration;

// PRIVON 0.4.1 (041-JP-WP01 / WP01R) -- the Japanese detection cores. Pure functions over a JAPAN-PRIVATE folded rendering of the raw text (JpText, below) that return
// spans and canonical values in folded coordinates; JpCandidateDetectorBase maps them back to exact raw UTF-16 spans. The shared NormalizedView / TextNormalizer is
// not used and not changed.
//
// DESIGN RULES (all enforced by tests, none by convention):
//   * A bare run of digits is NEVER a Japanese identifier. My Number, passport, driver's licence, residence card and bank account are recognised only next to a
//     Japanese label AND in the exact shape the official source gives; My Number must also pass the check-digit rule of the Soumu-sho order.
//   * Label and value must be CLOSE: every gap between them is bounded (a few blanks, one separator, at most one line break), so a value on an unrelated row is never
//     joined to a label. Tabs, pipes and one line break are real separators (TSV / markdown tables); a header row is not paired with a value row (documented limit).
//   * Every quantifier is bounded; no pattern can backtrack quadratically on a long run of blanks. The overlap bookkeeping is a sort and a sweep. A match timeout stays
//     as the last line of defence -- an exception from a detector fails the WHOLE scan (Korean and Global protection included), so the patterns must never reach it.
//   * No core reads settings, storage, the clock or the network.
//
// OFFICIAL BASIS (see docs/japan-pack.md for the table and for what was NOT verified against a primary text):
//   My Number    -- Soumu-sho order No. 85 of 2014, art. 5: 11 digits + 1 check digit, Qn = n+1 (1..6) / n-5 (7..11), remainder <= 1 gives 0.
//   passport / driver's licence / My Number -- "individual identification codes" in the Cabinet Order for the Act on the Protection of Personal Information, art. 1.
//   phone        -- Soumu-sho numbering plan: 070/080/090/050 are 11 digits, fixed-line numbers 10 digits (two-digit area codes 03, 04 and 06 exist: the city of
//                   Tokorozawa prints 04-2998-1111). 060 + 1..9 is the format the December 2024 plan change added; the carriers announced on 2026-07-08 that
//                   service start is POSTPONED with no new date, so it is recognised as a future-compatible format, NOT as a number in use.
//   residence card number -- Immigration Services Agency specimen: 2 letters + 8 digits + 2 letters.
//   bank account -- Zengin transfer format: 7-digit account number. (Japan Post Bank uses a different 5-digit symbol + 8-digit number: not read; deferred.)
internal static class JpPatterns
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    // Not RegexOptions.Compiled (0.4.7): compiling every expression of a pack to IL at its first use cost seconds of CPU at the first protection after a country is switched on; the interpreter builds at once and is fast enough for clipboard-sized text.
    public const RegexOptions Options = RegexOptions.CultureInvariant;
    public const RegexOptions IgnoreCaseOptions = Options | RegexOptions.IgnoreCase;

    /// <summary>One hyphen-like character: ASCII hyphen, U+2010..2015, minus sign U+2212, the prolonged sound mark U+30FC (full-width hyphen-minus is folded to '-').</summary>
    public const string Hy = @"[\-‐-―−ー]";

    /// <summary>One group separator inside a number: a blank or a hyphen-like character.</summary>
    public const string Sep = @"(?:[ ]|[\-‐-―−ー])";

    private const string Line = @"(?:\r?\n[ \t|]{0,6})?";

    /// <summary>
    /// After a label whose own wording already says "number" (番号, No., ナンバー): either up to 6 blanks, or up to 6 blanks + one separator or subject particle + up to
    /// 6 blanks; then at most ONE line break (then only blanks or table pipes). The value must START right after it. Everything is bounded.
    /// </summary>
    public const string GapOpt = @"(?:[ \t]{0,6}|[ \t]{0,6}(?:[:=#|,、]|は|が)[ \t]{0,6})" + Line;

    /// <summary>
    /// After a SHORT label (口座, 免許証 ...): a real separator is required -- a separator character or particle, a tab, or a line break. A blank alone is not enough.
    /// </summary>
    public const string GapReq =
        @"(?:[ \t]{0,6}(?:[:=#|,、]|は|が)[ \t]{0,6}" + Line + @"|[ ]{0,6}\t[ \t]{0,6}" + Line + @"|[ \t]{0,6}\r?\n[ \t|]{0,6})";

    // Not RegexOptions.Compiled (0.4.7): see the note on Options above.
    public static Regex Make(string pattern, bool ignoreCase = false) =>
        new(pattern, ignoreCase ? IgnoreCaseOptions : Options, Timeout);

    public static string Digits(string s)
    {
        var buffer = new char[s.Length];
        int n = 0;
        foreach (char c in s)
        {
            if (c >= '0' && c <= '9') buffer[n++] = c;
        }

        return new string(buffer, 0, n);
    }
}

/// <summary>Code-point classes shared by the cores. Surrogate pairs are one character everywhere.</summary>
internal static class JpChars
{
    public static bool IsHiragana(int cp) => cp is >= 0x3041 and <= 0x3096;

    public static bool IsKatakanaLetter(int cp) => cp is >= 0x30A1 and <= 0x30FA;

    public static bool IsKatakana(int cp) => IsKatakanaLetter(cp) || cp is 0x30FC or 0x30FB or (>= 0x31F0 and <= 0x31FF);

    /// <summary>CJK ideographs: the BMP blocks, the compatibility block, and the supplementary planes (extension B and later, which are surrogate pairs in UTF-16).</summary>
    public static bool IsKanji(int cp) =>
        cp is (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or 0x3005 or 0x3007 or (>= 0x20000 and <= 0x323AF);

    public static bool IsNameChar(int cp) => IsKanji(cp) || IsHiragana(cp) || IsKatakana(cp);

    /// <summary>The code point starting at <paramref name="i"/> and its length in UTF-16 units (a lone surrogate is returned as itself).</summary>
    public static int At(string t, int i, out int length)
    {
        char c = t[i];
        if (char.IsHighSurrogate(c) && i + 1 < t.Length && char.IsLowSurrogate(t[i + 1]))
        {
            length = 2;
            return char.ConvertToUtf32(c, t[i + 1]);
        }

        length = 1;
        return c;
    }
}

/// <summary>
/// A Japan-private rendering of one raw text: full-width ASCII (letters, digits, punctuation) folded to ASCII, the ideographic space to a blank, half-width katakana (with
/// its voiced and semi-voiced marks and the half-width prolonged mark U+FF70) to full-width, compatibility ideographs to their unified forms, zero-width characters
/// removed -- WITHOUT a global compatibility normalization and with an exact map back to the raw UTF-16 positions. A raw character pair that becomes one folded
/// character (a half-width kana + its voiced mark) maps to the whole pair; a surrogate pair maps to the whole pair, so a span can never split it.
/// </summary>
internal sealed class JpText
{
    private static readonly ConditionalWeakTable<string, JpText> Cache = new();

    private readonly int[] _rawStart;
    private readonly int[] _rawEnd;

    private JpText(string folded, int[] rawStart, int[] rawEnd)
    {
        Folded = folded;
        _rawStart = rawStart;
        _rawEnd = rawEnd;
    }

    public string Folded { get; }

    /// <summary>The folded text of this raw string; built once per scan (every detector of a scan shares the same raw string instance).</summary>
    public static JpText For(string raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return Cache.GetValue(raw, Build);
    }

    /// <summary>
    /// A canonical value that is always a valid Unicode scalar sequence: an unpaired surrogate (a truncated emoji, a broken paste) becomes U+FFFD. The shared resolver rejects a
    /// candidate whose canonical value is not valid, and a rejected candidate fails the WHOLE scan (Korean and Global protection included); the canonical value is only used to
    /// compare and group values, never to rewrite text, so sanitizing it cannot move or shorten a raw span.
    /// </summary>
    public static string Sanitize(string value)
    {
        StringBuilder? sb = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsHighSurrogate(c) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
            {
                sb?.Append(c).Append(value[i + 1]);
                i++;
            }
            else if (char.IsSurrogate(c))
            {
                sb ??= new StringBuilder(value.Length).Append(value, 0, i);
                sb.Append('�');
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString() ?? value;
    }

    // Normalization of a valid code point cannot fail; the guard keeps an unexpected platform behaviour (for example an unassigned compatibility code point) from failing the scan.
    private static string SafeNormalize(string s, NormalizationForm form)
    {
        try
        {
            return s.Normalize(form);
        }
        catch (ArgumentException)
        {
            return s;
        }
    }

    /// <summary>The exact raw span of a folded span.</summary>
    public RawSpan ToRaw(int start, int length)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        int rawStart = _rawStart[start];
        return new RawSpan(rawStart, _rawEnd[start + length - 1] - rawStart);
    }

    private static JpText Build(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        var starts = new List<int>(raw.Length);
        var ends = new List<int>(raw.Length);

        void Append(string s, int rawStart, int rawEnd)
        {
            foreach (char c in s)
            {
                sb.Append(c);
                starts.Add(rawStart);
                ends.Add(rawEnd);
            }
        }

        for (int i = 0; i < raw.Length;)
        {
            char c = raw[i];
            if (c is '\u200B' or '\u200C' or '\u200D' or '\uFEFF')
            {
                i++;
                continue;
            }

            if (char.IsHighSurrogate(c) && i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
            {
                int cp = char.ConvertToUtf32(c, raw[i + 1]);
                string pair = raw.Substring(i, 2);
                // compatibility ideographs of the supplementary plane have a canonical (NFC) unified form; every other pair stays as it is
                Append(cp is >= 0x2F800 and <= 0x2FA1D ? SafeNormalize(pair, NormalizationForm.FormC) : pair, i, i + 2);
                i += 2;
                continue;
            }

            if (c >= '\uFF01' && c <= '\uFF5E')
            {
                Append(((char)(c - 0xFEE0)).ToString(), i, i + 1);
                i++;
            }
            else if (c == '\u3000')
            {
                Append(" ", i, i + 1);
                i++;
            }
            else if (c >= '\uFF66' && c <= '\uFF9F')
            {
                if (c is not ('\uFF9E' or '\uFF9F') && i + 1 < raw.Length && raw[i + 1] is '\uFF9E' or '\uFF9F')
                {
                    Append(SafeNormalize(raw.Substring(i, 2), NormalizationForm.FormKC), i, i + 2);   // a half-width kana + its (semi-)voiced mark
                    i += 2;
                }
                else
                {
                    Append(SafeNormalize(c.ToString(), NormalizationForm.FormKC), i, i + 1);
                    i++;
                }
            }
            else if (c >= '\uF900' && c <= '\uFAFF')
            {
                Append(SafeNormalize(c.ToString(), NormalizationForm.FormC), i, i + 1);
                i++;
            }
            else
            {
                Append(c.ToString(), i, i + 1);
                i++;
            }
        }

        return new JpText(sb.ToString(), starts.ToArray(), ends.ToArray());
    }
}

/// <summary>One finding in the folded text. The detector maps it to a raw span; the core never sees the raw text.</summary>
internal readonly record struct JpHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence)
{
    /// <summary>Position, length and classification only: the canonical value is personal data and is never printed.</summary>
    public override string ToString() => $"JpHit {{ Start = {Start}, Length = {Length}, Level = {Level} }}";
}

/// <summary>My Number (kojin bango): the official check-digit rule plus the labelled-field scan.</summary>
public static class JpMyNumber
{
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:マイナンバー(?:カード)?|個人番号|(?<![A-Za-z])My[ ]?Number)(?:番号)?" +
        @"(?:[ \t]{0,3}[(][^)\r\n]{1,10}[)])?" + JpPatterns.GapOpt +
        @"(?<![0-9])(?<v>[0-9]{4}" + JpPatterns.Sep + @"?[0-9]{4}" + JpPatterns.Sep + @"?[0-9]{4})(?![0-9])", ignoreCase: true);

    /// <summary>
    /// True when <paramref name="twelveDigits"/> is exactly 12 ASCII digits whose last digit is the check digit of the first eleven under Soumu-sho order
    /// No. 85 (2014) art. 5: sum of Pn*Qn (n counted from the right of the 11 digits; Qn = n+1 for 1..6, n-5 for 7..11); the check digit is 0 when the
    /// remainder mod 11 is 0 or 1, else 11 - remainder.
    /// </summary>
    public static bool IsValid(string? twelveDigits)
    {
        if (twelveDigits is null || twelveDigits.Length != 12) return false;
        foreach (char c in twelveDigits)
        {
            if (c < '0' || c > '9') return false;
        }

        int sum = 0;
        for (int n = 1; n <= 11; n++)
        {
            int p = twelveDigits[11 - n] - '0';
            int q = n <= 6 ? n + 1 : n - 5;
            sum += p * q;
        }

        int remainder = sum % 11;
        int expected = remainder <= 1 ? 0 : 11 - remainder;
        return expected == twelveDigits[11] - '0';
    }

    internal static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            string digits = JpPatterns.Digits(v.Value);
            if (!IsValid(digits)) continue;
            hits.Add(new JpHit(v.Index, v.Length, digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        return hits;
    }
}

internal static class JpPassportCore
{
    // Japanese labels only: an English "Passport No." is shared with other countries whose numbers have the same 2 letters + 7 digits shape. The shape is
    // specific enough that the short labels (旅券, パスポート) need no separator.
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:旅券|パスポート)(?:の)?(?:番号|ナンバー|No\.?|#)?" + JpPatterns.GapOpt +
        @"(?<![A-Za-z0-9])(?<v>[A-Za-z]{2}[0-9]{7})(?![A-Za-z0-9])", ignoreCase: true);

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new JpHit(v.Index, v.Length, v.Value.ToUpperInvariant(), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        return hits;
    }
}

internal static class JpDriverLicenseCore
{
    private const string Labels = @"(?:運転免許証|運転免許|免許証|免許)";

    // "免許証番号 123..." (the label says "number": a separator is optional) or "免許証: 123..." / "免許証<TAB>123..." (a short label: a real separator is required --
    // a bare 12-digit run after the word "licence" is not enough).
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:" + Labels + @"(?:の)?(?:番号|ナンバー|No\.?)" + JpPatterns.GapOpt + "|" + Labels + JpPatterns.GapReq + ")" +
        @"(?<![0-9])(?<v>[0-9]{4}" + JpPatterns.Sep + @"?[0-9]{4}" + JpPatterns.Sep + @"?[0-9]{4})(?![0-9])", ignoreCase: true);

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new JpHit(v.Index, v.Length, JpPatterns.Digits(v.Value), RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        return hits;
    }
}

internal static class JpResidenceCardCore
{
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:在留カード(?:の)?(?:番号|ナンバー|No\.?)?|(?<![A-Za-z])Residence[ ]?Card(?:[ ]?(?:No\.?|Number|#))?)" + JpPatterns.GapOpt +
        @"(?<![A-Za-z0-9])(?<v>[A-Za-z]{2}[0-9]{8}[A-Za-z]{2})(?![A-Za-z0-9])", ignoreCase: true);

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new JpHit(v.Index, v.Length, v.Value.ToUpperInvariant(), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        return hits;
    }
}

internal static class JpBankAccountCore
{
    // After the seven digits: not an amount, not a decimal or a thousands-grouped number (普通預金 1234567円, 当座：5000000円, 1234567.5, 1234567,000).
    private const string NotAnAmount =
        @"(?![0-9])(?![.][0-9])(?![ ]{0,2}(?:円|万|億|ドル|ユーロ|%|件|個|人|台|枚|点|歳|才))";

    // "1234567,000" after a plain label is a thousands-grouped amount; the same digits in a delimited row ("普通,1234567,001", "普通,1234567,0312345678") are a cell followed by
    // another cell. The delimiter between the label and the value (a comma, a tab, a pipe) is what tells them apart.
    private static readonly Regex ThousandsGroup = JpPatterns.Make(@"\G,[0-9]{3}(?![0-9])");

    // 1. "口座番号 1234567" -- the label says "number": a separator is optional.
    // 2. "口座: 1234567" / "口座<TAB>1234567" -- the short label needs a real separator.
    // 3. "普通 1234567" / "当座：1234567" -- the account type that transfer instructions put before the number.
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:(?:預金)?口座(?:番号|ナンバー|No\.?)" + JpPatterns.GapOpt + @"|(?:預金)?口座" + JpPatterns.GapReq +
        @"|(?:普通|当座|貯蓄)(?:預金)?(?:口座)?" + JpPatterns.GapOpt + ")" +
        @"(?<![0-9])(?<v>[0-9]{7})" + NotAnAmount, ignoreCase: true);

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            int afterValue = v.Index + v.Length;
            bool delimited = text.AsSpan(m.Index, v.Index - m.Index).IndexOfAny(",\t|、") >= 0;
            if (!delimited && ThousandsGroup.Match(text, afterValue).Success) continue;        // an amount written with a thousands separator, not an account
            hits.Add(new JpHit(v.Index, v.Length, v.Value, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        return hits;
    }
}

internal static class JpPhoneCore
{
    private static readonly string[] ServicePrefixes = ["0120", "0570", "0800", "0990", "0180", "0910", "010"];
    private static readonly string[] MobilePrefixes = ["050", "060", "070", "080", "090"];

    // 070/080/090 and 050: 3 + 4 + 4 (11 digits). 060 is the format the 2024-12 plan change added (1..9 follows); its service start was postponed on 2026-07-08,
    // so this is a future-compatible format, not a claim that 060 numbers are in use.
    private static readonly Regex Mobile = JpPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + JpPatterns.Hy + @")(?<p>0[5789]0|060)(?<s1>" + JpPatterns.Sep + @"?)(?<m>[0-9]{4})(?<s2>" + JpPatterns.Sep + @"?)(?<l>[0-9]{4})(?![0-9])");

    private static readonly Regex International = JpPatterns.Make(
        @"(?<![0-9])[+](?:81)" + JpPatterns.Sep + @"?(?:\(0\)" + JpPatterns.Sep + @"?)?(?<n>[1-9](?:" + JpPatterns.Sep + @"?[0-9]){8,9})(?![0-9])");

    // 0A-BBBB-CCCC (A = 3, 4, 6), 0AB-CCC-DDDD, 0ABC-DD-EEEE, 0ABCD-E-FFFF: area code + exchange are 6 digits, subscriber 4. Hyphens only (no blanks).
    private static readonly Regex Landline = JpPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + JpPatterns.Hy + @")(?<a>0[1-9][0-9]{0,3})" + JpPatterns.Hy + @"(?<b>[0-9]{1,4})" + JpPatterns.Hy + @"(?<c>[0-9]{4})(?![0-9])");

    private static readonly Regex LandlineParen = JpPatterns.Make(
        @"(?<![0-9])[(](?<a>0[1-9][0-9]{0,3})[)][ ]?(?<b>[0-9]{1,4})(?:" + JpPatterns.Hy + @"|[ ])(?<c>[0-9]{4})(?![0-9])");

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var all = new List<JpHit>();

        void Add(Match m, string canonical) =>
            all.Add(new JpHit(m.Index, m.Length, canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S));

        foreach (Match m in Mobile.Matches(text))
        {
            string prefix = m.Groups["p"].Value;
            string mid = m.Groups["m"].Value;
            if (prefix == "060" && mid[0] == '0') continue;
            Add(m, prefix + mid + m.Groups["l"].Value);
        }

        foreach (Match m in International.Matches(text))
        {
            string digits = JpPatterns.Digits(m.Groups["n"].Value);
            if (digits.Length == 10)
            {
                bool mobile = (digits[0] is '5' or '7' or '8' or '9' && digits[1] == '0') || (digits.StartsWith("60", StringComparison.Ordinal) && digits[2] != '0');
                if (!mobile) continue;
            }
            else if (IsServiceOrMobile("0" + digits)) continue;

            Add(m, "0" + digits);
        }

        foreach (Match m in Landline.Matches(text))
        {
            if (LandlineShapeOk(m)) Add(m, m.Groups["a"].Value + m.Groups["b"].Value + m.Groups["c"].Value);
        }

        foreach (Match m in LandlineParen.Matches(text))
        {
            if (LandlineShapeOk(m)) Add(m, m.Groups["a"].Value + m.Groups["b"].Value + m.Groups["c"].Value);
        }

        // Overlaps are resolved by one sort and one sweep (leftmost, then longest): linear after the sort, never a pairwise comparison.
        all.Sort(static (x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : y.Length.CompareTo(x.Length));
        var hits = new List<JpHit>(all.Count);
        int lastEnd = 0;
        foreach (var h in all)
        {
            if (h.Start < lastEnd) continue;
            hits.Add(h);
            lastEnd = h.Start + h.Length;
        }

        return hits;
    }

    private static bool LandlineShapeOk(Match m)
    {
        string a = m.Groups["a"].Value;
        string b = m.Groups["b"].Value;
        if (a.Length + b.Length != 6) return false;                                                    // fixed-line numbers are 10 digits in all
        if (a.Length == 2 && a != "03" && a != "04" && a != "06") return false;                       // two-digit area codes: 03, 04 (e.g. Tokorozawa 04-2998-xxxx) and 06
        return !IsServiceOrMobile(a);
    }

    private static bool IsServiceOrMobile(string digitsWithLeadingZero)
    {
        foreach (var p in ServicePrefixes)
        {
            if (digitsWithLeadingZero.StartsWith(p, StringComparison.Ordinal)) return true;
        }

        return digitsWithLeadingZero.Length == 3 && Array.IndexOf(MobilePrefixes, digitsWithLeadingZero) >= 0;
    }
}

internal static class JpAddressCore
{
    // The 47 prefectures (JIS X 0401 / the Japan Post postal-code data list them in this order).
    private static readonly string[] Prefectures =
    [
        "北海道", "青森県", "岩手県", "宮城県", "秋田県", "山形県", "福島県", "茨城県", "栃木県", "群馬県", "埼玉県", "千葉県", "東京都", "神奈川県",
        "新潟県", "富山県", "石川県", "福井県", "山梨県", "長野県", "岐阜県", "静岡県", "愛知県", "三重県", "滋賀県", "京都府", "大阪府", "兵庫県",
        "奈良県", "和歌山県", "鳥取県", "島根県", "岡山県", "広島県", "山口県", "徳島県", "香川県", "愛媛県", "高知県", "福岡県", "佐賀県", "長崎県",
        "熊本県", "大分県", "宮崎県", "鹿児島県", "沖縄県",
    ];

    private const int MaxBody = 80;

    private static readonly Regex Prefecture = JpPatterns.Make("(?:" + string.Join("|", Prefectures) + ")");

    // A house-number element. "2丁目8" / "2丁目8番地" / "2丁目8番1号" / "3丁目 4番 5号" / "1番" / "3号室" / hyphen-joined numbers "1-2-3". A kanji-numeral element directly followed
    // by 町/区/村/市 is a town name ("一番町"), not a number.
    private const string Num = @"(?:[0-9]{1,4}|[一二三四五六七八九十百]{1,4})";

    // After "丁目" the house number is short: up to three elements of at most three digits ("8", "8-1", "8-1-5", "123-45"), set off from what follows (no digit, no hyphen and digit
    // right after it). A longer or grouped number after "丁目" is an independent value (a card "4111-1111-1111-1111", an account "110-123-456789", an SSN "123-45-6789", a phone
    // "202-555-0123"): the address then ends at "丁目" instead of swallowing a fragment of it.
    //
    // Every numeric element starts at a digit-run boundary (a house number is never the tail of a longer number such as a Korean resident number or a card number) and never
    // starts with 0 (no house number does; a leading 0 is the trunk prefix of a phone number: 03-1234-5678, 010-1234-5678, 090-...). A chain that follows "+81 " is a phone number.
    // The chain's total length is capped in code (IsPhoneLike): a 9..11 digit chain is a phone number, not a house number.
    private static readonly Regex Block = JpPatterns.Make(
        @"(?<![0-9])" + Num + @"丁目(?:[ ]?[1-9][0-9]{0,2}(?:" + JpPatterns.Hy + @"[0-9]{1,3}){0,2}(?!" + JpPatterns.Hy + @"?[0-9])(?:番地|番|号室|号)?)?(?:の[0-9]{1,4})*" +
        "|" + @"(?<![0-9])" + Num + @"(?:番地|番|号室|号)(?![町区村市])(?:の[0-9]{1,4})*" +
        "|" + @"(?<![0-9])(?<![0-9]" + JpPatterns.Hy + @")(?<![+][0-9]{1,3}[ ]?)[1-9][0-9]{0,3}(?:" + JpPatterns.Hy + @"[0-9]{1,4}){1,3}(?!" + JpPatterns.Hy + @"?[0-9])");

    private const int MaxChainDigits = 8;

    // A hyphen-joined chain with more digits than any house number is a phone-number shape.
    private static bool IsPhoneLike(string block)
    {
        if (block.IndexOfAny(['丁', '番', '号']) >= 0) return false;
        int digits = 0;
        foreach (char c in block)
        {
            if (c >= '0' && c <= '9') digits++;
        }

        return digits > MaxChainDigits;
    }

    // A building name and room after the address. Recognised only through a building keyword; an unrecognised building name stays OUTSIDE the span (documented limit).
    private const string Keyword = "(?:ビルディング|ビル|マンション|ハイツ|コーポ|アパート|レジデンス|タワー|ヒルズ|荘|メゾン|パレス|コート|プラザ|ハウス)";
    private const string Room = @"(?:[ ]?[0-9]{1,4}(?:号室|号|階|F|f))?";

    private static readonly Regex Tail = JpPatterns.Make(
        @"\G(?:[ァ-ヺー・一-鿿々A-Za-z0-9]{1,25}?" + Keyword + Room +
        @"|[ ](?:[^\s、。，,;；|]{1,25}?" + Keyword + Room + @"|[0-9]{1,4}(?:号室|号|階|F|f)))");

    // 041-JP-TRIGGER-16 (D1) / -18 (boundary refinement). A building name WITHOUT a recognised keyword ("新宿ハイム", "サニーテラス") followed by its room ("101号室", "3階", "3F") used to
    // stay outside the span, in plain text beside a protected address. The candidate is ONE token of 2..25 letters (katakana, kanji, ASCII letters; digits only after the first
    // character; never a hiragana word, so a sentence "に行きます 3階" is no building) that directly follows the last house-number element (at most two blanks, like every component of an
    // address) and is immediately followed by a designator: a number plus 号室/号/階/F/f. The designator is the evidence, and BuildingTailLength decides whether it is enough:
    //   * 号室 (a room) is specific to a dwelling and is enough for any such token;
    //   * 階 / 号 / F / f also end ordinary text ("会議 3階", "台風 5号", "TEL 03F"), so they need a second piece of evidence: the token contains a katakana letter, as nearly every
    //     name of a building without a keyword does ("ハイム", "テラス", "グランド新宿"), or the name ends with the building noun 館 (BuildingNouns, TRIGGER-19, "安田生命館 12階"); any other
    //     kanji-only or ASCII-only name with only such a mark is NOT claimed (documented limit);
    //   * a token that STARTS with a field label ("氏名山田太郎", "電話番号...") is that field glued to its value, never a building;
    //   * the designator must END a word: "3階建て" (storeys), "3号線", "3号館", "3Fax" are not floors/rooms of this address and are never cut in the middle.
    // A name with no designator, or an independent number after it ("新宿ハイム 03-1234-5678"), is not claimed. Only used when the keyword Tail did not match; the span ends at the
    // designator, so the text after it is never taken, and a line break (not a blank) still ends the address.
    private static readonly Regex KeywordlessTail = JpPatterns.Make(
        @"\G[ ]{0,2}(?<name>[ァ-ヺー・一-鿿々A-Za-z][ァ-ヺー・一-鿿々A-Za-z0-9]{1,24}?)[ ]{0,2}[0-9]{1,4}(?<mark>号室|号|階|F|f)");

    // 041-JP-TRIGGER-18. A building whose KEYWORD is only the front part of its name ("パークハウス新宿 101号室", "グランドメゾン新宿 12階"): the keyword Tail stops at the keyword and used
    // to leave the rest of the name and the room in plain text. When the keyword Tail matched WITHOUT a room, the rest of the name may follow it DIRECTLY (no blank; a blank-separated
    // rest is several tokens, a documented limit) and is claimed together with its designator. The keyword already proves the building, so any designator is enough here; the word-end
    // rule above still applies.
    private static readonly Regex KeywordContinuation = JpPatterns.Make(
        @"\G(?<name>[ァ-ヺー・一-鿿々A-Za-z][ァ-ヺー・一-鿿々A-Za-z0-9]{0,24}?)[ ]{0,2}[0-9]{1,4}(?<mark>号室|号|階|F|f)");

    private static readonly Regex EndsWithDesignator = JpPatterns.Make(@"(?:号室|号|階|F|f)$");

    // The length of the building/room tail that follows the address at <from> (0 = none). The keyword Tail decides first and is unchanged; the two rules above only add to it.
    private static int BuildingTailLength(string text, int from)
    {
        var tail = Tail.Match(text, from);
        if (tail.Success)
        {
            if (EndsWithDesignator.IsMatch(tail.Value)) return tail.Length;

            var rest = KeywordContinuation.Match(text, from + tail.Length);
            return rest.Success && EndsAtWordBoundary(text, rest) ? tail.Length + rest.Length : tail.Length;
        }

        var building = KeywordlessTail.Match(text, from);
        if (!building.Success) return 0;

        string name = building.Groups["name"].Value;
        if (StartsWithFieldLabel(name)) return 0;
        if (building.Groups["mark"].Value != "号室" && !HasKatakanaLetter(name) && !EndsWithBuildingNoun(name)) return 0;

        return EndsAtWordBoundary(text, building) ? building.Length : 0;
    }

    private static bool StartsWithFieldLabel(string name)
    {
        foreach (var label in JpNameCore.FieldWords)
        {
            if (name.StartsWith(label, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    // 041-JP-TRIGGER-19 (Controller-approved, LIMITED). The building nouns that, at the END of a name, are the second piece of evidence for the weak marks (階 / 号 / F / f) when the name
    // has no katakana letter ("安田生命館 12階"). A closed list, deliberately ONE entry:
    //   館  -- the ending of building-use words that the Building Standard Law material names (映画館, 体育館, 旅館) and of the names of halls and annexes (会館, 本館, 別館).
    // Candidates considered and NOT added, because no primary source or repository evidence supports them as building-name endings in an address (a building name is chosen by its owner
    // and no address standard defines it): 邸 (a person's residence), 棟 (a unit or wing count, "A棟"), 寮 (colloquial; the statute's word is 寄宿舎). Each is pinned as a limit by a test, so
    // adding one is a decision. An ASCII-only name ("ABC 3F") is never widened: nothing separates it from "TEL 03F".
    private static readonly char[] BuildingNouns = ['館'];

    private static bool EndsWithBuildingNoun(string name) => name.Length > 0 && Array.IndexOf(BuildingNouns, name[^1]) >= 0;

    private static bool HasKatakanaLetter(string name)
    {
        foreach (char c in name)
        {
            if (JpChars.IsKatakanaLetter(c)) return true;
        }

        return false;
    }

    // "3階建て" (storeys), "3号線" (a route), "3号館" (a building number), "3Fax" are not a floor or room of the address: the designator must not be the beginning of a longer word.
    private static bool EndsAtWordBoundary(string text, Match m)
    {
        int end = m.Index + m.Length;
        if (end >= text.Length) return true;

        char next = text[end];
        return m.Groups["mark"].Value switch
        {
            "階" => next != '建',
            "号" => next is not ('線' or '館' or '棟'),
            "F" or "f" => !char.IsAsciiLetterOrDigit(next),
            _ => true,
        };
    }

    private static readonly Regex PostalBefore = JpPatterns.Make(
        @"(?:〒[ ]*)?(?<![0-9])(?<![0-9]" + JpPatterns.Hy + @")[0-9]{3}(?:" + JpPatterns.Hy + @")?[0-9]{4}[ ]*$|〒[ ]*$");

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        int resume = 0;

        foreach (Match pref in Prefecture.Matches(text))
        {
            if (pref.Index < resume) continue;

            int bodyStart = pref.Index + pref.Length;
            int bodyEnd = BodyEnd(text, bodyStart);

            int municipality = text.AsSpan(bodyStart, bodyEnd - bodyStart).IndexOfAny("市区町村郡");
            if (municipality < 0) continue;

            // Every house-number element after the municipality designator, as long as they stay close together. Bounded to this candidate's body: scanning to the end
            // of the text for every prefecture hit would make a long text quadratic.
            int blockFrom = bodyStart + municipality + 1;
            int addressEnd = -1;
            for (var b = Block.Match(text, blockFrom, bodyEnd - blockFrom); b.Success; b = b.NextMatch())
            {
                if (IsPhoneLike(b.Value)) continue;

                // The first house-number element follows the town name; every later one follows the previous with blanks ONLY. An address is never extended across another field's
                // label, a name, or a sentence ("…2-8-1 氏名 山田太郎 電話 1234-5678"); a building name with a recognised keyword is the Tail's business.
                if (addressEnd >= 0 ? !BlanksOnly(text, addressEnd, b.Index) : !IsTownName(text, blockFrom, b.Index)) break;
                addressEnd = b.Index + b.Length;
            }

            if (addressEnd < 0) continue;

            addressEnd += BuildingTailLength(text, addressEnd);

            int start = pref.Index;
            int lookBack = Math.Min(start, 16);
            var postal = PostalBefore.Match(text.Substring(start - lookBack, lookBack));
            if (postal.Success && postal.Length > 0) start = start - lookBack + postal.Index;

            hits.Add(new JpHit(start, addressEnd - start, text.Substring(start, addressEnd - start), RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S));
            resume = addressEnd;
        }

        return hits;
    }

    // At most two blanks and nothing else between two house-number elements.
    private static bool BlanksOnly(string text, int from, int to)
    {
        if (to - from > 2) return false;
        for (int i = from; i < to; i++)
        {
            if (text[i] != ' ') return false;
        }

        return true;
    }

    // What lies between the municipality designator and the first house-number element is the town name: at most 40 characters in at most two blank-separated pieces, none of them
    // the label of another field. "東京都新宿区 氏名 山田太郎 2-3" has no town name, so it has no address.
    private static bool IsTownName(string text, int from, int to)
    {
        if (to - from > 40) return false;
        var pieces = text.Substring(from, to - from).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (pieces.Length > 2) return false;
        foreach (var piece in pieces)
        {
            if (JpNameCore.FieldWords.Contains(piece)) return false;
        }

        return true;
    }

    // The address body: Japanese characters, digits and hyphens; a run of one or two blanks is allowed BETWEEN body characters ("東京都 新宿区 西新宿2-8-1").
    private static int BodyEnd(string text, int start)
    {
        int j = start;
        while (j < text.Length && j - start < MaxBody)
        {
            if (IsBodyChar(text, j, out int length))
            {
                j += length;
                continue;
            }

            if (text[j] == ' ')
            {
                int k = j;
                while (k < text.Length && text[k] == ' ' && k - j < 2) k++;
                if (k < text.Length && text[k] != ' ' && IsBodyChar(text, k, out _))
                {
                    j = k;
                    continue;
                }
            }

            break;
        }

        return j;
    }

    private static bool IsBodyChar(string text, int i, out int length)
    {
        int cp = JpChars.At(text, i, out length);
        return JpChars.IsNameChar(cp) || (cp >= '0' && cp <= '9') || cp == '-' || (cp >= 0x2010 && cp <= 0x2015) || cp == 0x2212;
    }
}
