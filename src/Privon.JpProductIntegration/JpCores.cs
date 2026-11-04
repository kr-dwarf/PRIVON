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

    public const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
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
            if (c is '​' or '‌' or '‍' or '﻿')
            {
                i++;
                continue;
            }

            if (char.IsHighSurrogate(c) && i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
            {
                int cp = char.ConvertToUtf32(c, raw[i + 1]);
                string pair = raw.Substring(i, 2);
                // compatibility ideographs of the supplementary plane have a canonical (NFC) unified form; every other pair stays as it is
                Append(cp is >= 0x2F800 and <= 0x2FA1D ? pair.Normalize(NormalizationForm.FormC) : pair, i, i + 2);
                i += 2;
                continue;
            }

            if (c >= '！' && c <= '～')
            {
                Append(((char)(c - 0xFEE0)).ToString(), i, i + 1);
                i++;
            }
            else if (c == '　')
            {
                Append(" ", i, i + 1);
                i++;
            }
            else if (c >= 'ｦ' && c <= 'ﾟ')
            {
                if (c is not ('ﾞ' or 'ﾟ') && i + 1 < raw.Length && raw[i + 1] is 'ﾞ' or 'ﾟ')
                {
                    Append(raw.Substring(i, 2).Normalize(NormalizationForm.FormKC), i, i + 2);   // a half-width kana + its (semi-)voiced mark
                    i += 2;
                }
                else
                {
                    Append(c.ToString().Normalize(NormalizationForm.FormKC), i, i + 1);
                    i++;
                }
            }
            else if (c >= '豈' && c <= '﫿')
            {
                Append(c.ToString().Normalize(NormalizationForm.FormC), i, i + 1);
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
        @"(?![0-9])(?![,.][0-9])(?![ ]{0,2}(?:円|万|億|ドル|ユーロ|%|件|個|人|台|枚|点|歳|才))";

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

    private static readonly Regex Block = JpPatterns.Make(
        Num + @"丁目(?:[ ]?[0-9]{1,4}(?:" + JpPatterns.Hy + @"[0-9]{1,4}){0,2}(?:番地|番|号室|号)?)?(?:の[0-9]{1,4})*" +
        "|" + Num + @"(?:番地|番|号室|号)(?![町区村市])(?:の[0-9]{1,4})*" +
        "|[0-9]{1,4}(?:" + JpPatterns.Hy + @"[0-9]{1,4}){1,3}");

    // A building name and room after the address. Recognised only through a building keyword; an unrecognised building name stays OUTSIDE the span (documented limit).
    private const string Keyword = "(?:ビルディング|ビル|マンション|ハイツ|コーポ|アパート|レジデンス|タワー|ヒルズ|荘|メゾン|パレス|コート|プラザ|ハウス)";
    private const string Room = @"(?:[ ]?[0-9]{1,4}(?:号室|号|階|F|f))?";

    private static readonly Regex Tail = JpPatterns.Make(
        @"\G(?:[ァ-ヺー・一-鿿々A-Za-z0-9]{1,25}?" + Keyword + Room +
        @"|[ ](?:[^\s、。，,;；|]{1,25}?" + Keyword + Room + @"|[0-9]{1,4}(?:号室|号|階|F|f)))");

    private static readonly Regex PostalBefore = JpPatterns.Make(
        @"(?:〒[ ]*)?(?<![0-9])[0-9]{3}(?:" + JpPatterns.Hy + @")?[0-9]{4}[ ]*$|〒[ ]*$");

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
                if (addressEnd >= 0 && b.Index - addressEnd > 12) break;
                if (addressEnd < 0 && b.Index - blockFrom > 40) break;
                addressEnd = b.Index + b.Length;
            }

            if (addressEnd < 0) continue;

            var tail = Tail.Match(text, addressEnd);
            if (tail.Success) addressEnd += tail.Length;

            int start = pref.Index;
            int lookBack = Math.Min(start, 16);
            var postal = PostalBefore.Match(text.Substring(start - lookBack, lookBack));
            if (postal.Success && postal.Length > 0) start = start - lookBack + postal.Index;

            hits.Add(new JpHit(start, addressEnd - start, text.Substring(start, addressEnd - start), RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S));
            resume = addressEnd;
        }

        return hits;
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

internal static class JpNameCore
{
    private enum LabelKind { Specific, Reading, Generic, EnglishSpecific, EnglishGeneric }

    // How the value is set off from its label. Only an explicit boundary lets a name be protected without asking; the subject-particle form and a bare blank only ever ask.
    private enum Boundary { Explicit, Bracket, Particle, SpaceOnly }

    private static readonly Regex Label = JpPatterns.Make(
        @"(?<spec>氏[ ]?名|お名前|ご氏名|フルネーム|本名|(?<![ぁ-ヿ一-鿿々])[姓名](?=[ \t]{0,6}[:=]))" +
        @"|(?<read>ふりがな|フリガナ|ヨミガナ|よみがな|読み仮名)" +
        @"|(?<gen>名前)" +
        @"|(?<![A-Za-z])(?<espec>Full[ ]?Name|Family[ ]?Name|Given[ ]?Name|First[ ]?Name|Last[ ]?Name|Surname)(?=[ \t]{0,6}[:=])" +
        @"|(?<![A-Za-z])(?<egen>Name)(?=[ \t]{0,6}[:=])", ignoreCase: true);

    // Endings that make "label は <value> <ending>" a statement of a name rather than a sentence about the field.
    private static readonly string[] Copulas =
    [
        "でございます", "と申します", "と言います", "といいます", "でした", "ですが", "です", "だ",
    ];

    private static readonly string[] Honorifics = ["さま", "さん", "ちゃん", "くん", "様", "殿", "君"];

    // Function words that begin a phrase, not a name ("氏名または名称", "名前を付けて保存").
    private static readonly string[] FunctionPrefixes =
    [
        "及び", "および", "又は", "または", "若しくは", "もしくは", "並びに", "ならびに", "など", "等", "から", "まで", "について", "として", "による", "における", "に関",
        "を入力", "を記入", "を教え", "を付け", "を確認", "を選択", "を変更", "を保存", "を登録", "を表示",
    ];

    // Words of an interface or a form that are never a person's name. A closed heuristic list, not a name authority.
    private static readonly HashSet<string> NotNames = new(StringComparer.Ordinal)
    {
        "必須", "任意", "不要", "入力", "記入", "未入力", "未設定", "非公開", "公開", "表示", "非表示", "空欄", "変更", "保存", "登録", "確認", "選択", "削除", "解決", "検索",
        "一覧", "情報", "住所", "名称", "電話", "番号", "メール", "なし", "あり", "不明", "同上", "省略", "匿名", "本人", "自分", "個人", "法人", "会社", "団体", "姓名", "氏名",
        "名前", "お名前", "ふりがな", "フリガナ", "ヨミガナ", "よみがな",
    };

    private const int MaxTokenChars = 12;
    private const int MaxTokens = 3;

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        int resume = 0;

        foreach (Match label in Label.Matches(text))
        {
            if (label.Index < resume) continue;

            var kind = label.Groups["spec"].Success ? LabelKind.Specific
                : label.Groups["read"].Success ? LabelKind.Reading
                : label.Groups["gen"].Success ? LabelKind.Generic
                : label.Groups["espec"].Success ? LabelKind.EnglishSpecific
                : LabelKind.EnglishGeneric;

            if (!TryBoundary(text, label.Index + label.Length, out int valueStart, out var boundary, out char closer)) continue;

            var hit = ReadValue(text, valueStart, kind, boundary, closer);
            if (hit is null) continue;

            hits.Add(hit.Value);
            resume = hit.Value.Start + hit.Value.Length;
        }

        return hits;
    }

    // What follows the label: up to 6 blanks, then ONE of an explicit separator (: = | , 、), an opening bracket, a tab, a line break, the subject particle は/が, or
    // nothing but blanks. Adjacent text ("氏名を", "名前解決") is no boundary at all.
    private static bool TryBoundary(string t, int pos, out int valueStart, out Boundary boundary, out char closer)
    {
        valueStart = 0;
        boundary = Boundary.SpaceOnly;
        closer = '\0';

        int p = pos;
        int blanks = 0;
        bool tab = false;
        while (p < t.Length && blanks < 6 && (t[p] == ' ' || t[p] == '\t'))
        {
            if (t[p] == '\t') tab = true;
            p++;
            blanks++;
        }

        if (p >= t.Length) return false;
        char c = t[p];

        if (c is ':' or '=' or '|' or ',' or '、')
        {
            p++;
            valueStart = SkipBlanksAndOneLine(t, p);
            boundary = Boundary.Explicit;
            return true;
        }

        if (c is '「' or '『' or '(')
        {
            valueStart = p + 1;
            boundary = Boundary.Bracket;
            closer = c == '「' ? '」' : c == '『' ? '』' : ')';
            return true;
        }

        if (tab)
        {
            valueStart = SkipBlanksAndOneLine(t, p);
            boundary = Boundary.Explicit;
            return true;
        }

        if (c is '\r' or '\n')
        {
            valueStart = SkipBlanksAndOneLine(t, p);
            boundary = Boundary.Explicit;
            return true;
        }

        if (c is 'は' or 'が')
        {
            valueStart = p + 1;
            boundary = Boundary.Particle;
            return true;
        }

        if (blanks > 0)
        {
            valueStart = p;
            boundary = Boundary.SpaceOnly;
            return true;
        }

        return false;
    }

    // Up to 6 blanks, then at most ONE line break (then only blanks or table pipes): the label and its value are never further apart than that.
    private static int SkipBlanksAndOneLine(string t, int p)
    {
        int n = 0;
        while (p < t.Length && n < 6 && (t[p] == ' ' || t[p] == '\t')) { p++; n++; }
        if (p < t.Length && (t[p] == '\r' || t[p] == '\n'))
        {
            if (t[p] == '\r' && p + 1 < t.Length && t[p + 1] == '\n') p++;
            p++;
            n = 0;
            while (p < t.Length && n < 6 && (t[p] == ' ' || t[p] == '\t' || t[p] == '|')) { p++; n++; }
        }

        return p;
    }

    private static JpHit? ReadValue(string t, int start, LabelKind kind, Boundary boundary, char closer)
    {
        if (start >= t.Length) return null;

        bool generic = kind is LabelKind.Generic or LabelKind.EnglishGeneric;
        bool askOnly = generic || boundary is Boundary.Particle or Boundary.SpaceOnly;
        var level = askOnly ? RiskLevel.Level1 : RiskLevel.Level2;
        var confidence = askOnly ? DetectionConfidence.Medium : DetectionConfidence.High;
        bool structured = boundary is Boundary.Explicit or Boundary.Bracket;

        if (t[start] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z'))
        {
            // Latin-script names are read only after a Japanese specific label and an explicit boundary (氏名: Taro Yamada).
            if (kind is not (LabelKind.Specific or LabelKind.Reading) || !structured) return null;
            return ReadLatin(t, start, level, confidence, boundary, closer);
        }

        // Up to three tokens (family name, given name, ...) of Japanese name characters, a single blank between them. A token longer than any name, or a fourth
        // token, means this is not a name: refuse it rather than cut it (a half-protected value is worse than a refused one).
        int pos = start;
        int end = start;
        int tokens = 0;
        while (true)
        {
            int tokenEnd = ReadToken(t, pos, out int runes);
            if (runes == 0) break;
            if (runes > MaxTokenChars) return null;
            tokens++;
            end = tokenEnd;
            if (tokenEnd + 1 < t.Length && t[tokenEnd] == ' ' && IsNameCharAt(t, tokenEnd + 1))
            {
                if (tokens == MaxTokens) return null;
                pos = tokenEnd + 1;
                continue;
            }

            break;
        }

        if (tokens == 0) return null;

        // An honorific as the last token is not part of the name.
        int valueEnd = end;
        string lastToken = t.Substring(pos, end - pos);
        if (tokens > 1 && Array.IndexOf(Honorifics, lastToken) >= 0) valueEnd = pos - 1;

        // A copula after the value is prose, not name: "山田太郎です". Single trailing hiragana are stripped only when no explicit boundary says the field is structured.
        bool copula = false;
        foreach (var suffix in Copulas)
        {
            if (valueEnd - start > suffix.Length && string.CompareOrdinal(t, valueEnd - suffix.Length, suffix, 0, suffix.Length) == 0)
            {
                if (suffix.Length == 1 && structured) continue;
                valueEnd -= suffix.Length;
                copula = true;
                break;
            }
        }

        if (boundary == Boundary.Particle && !copula) return null;     // "氏名は田中一郎": a sentence about the field, not a statement of a name

        // The shape of what is left.
        int letters = 0;
        bool hasKanjiOrKatakana = false;
        bool hasHiragana = false;
        bool firstIsHiragana = false;
        for (int i = start; i < valueEnd;)
        {
            int cp = JpChars.At(t, i, out int len);
            i += len;
            if (cp == ' ') continue;
            if (letters == 0) firstIsHiragana = JpChars.IsHiragana(cp);
            letters++;
            if (JpChars.IsKanji(cp) || JpChars.IsKatakanaLetter(cp)) hasKanjiOrKatakana = true;
            else if (JpChars.IsHiragana(cp)) hasHiragana = true;
        }

        if (letters < 2) return null;

        string bare = string.Concat(t.AsSpan(start, valueEnd - start).ToString().Where(ch => ch != ' '));
        if (NotNames.Contains(bare) || Array.IndexOf(Copulas, bare) >= 0 || Array.IndexOf(Honorifics, bare) >= 0) return null;
        foreach (var prefix in FunctionPrefixes)
        {
            if (bare.StartsWith(prefix, StringComparison.Ordinal)) return null;
        }

        if (!hasKanjiOrKatakana)
        {
            // A hiragana-only run is a name only inside a structured field (or under a reading label) -- never when prose could follow it.
            bool allowed = hasHiragana && (kind == LabelKind.Reading || (structured && !copula));
            if (!allowed) return null;
        }

        if (!structured && firstIsHiragana && kind != LabelKind.Reading) return null;   // a phrase that starts with a particle, not a name

        if (boundary == Boundary.Particle && (letters > 8 || tokens > 2)) return null;

        if (boundary == Boundary.Bracket)
        {
            if (valueEnd >= t.Length || t[valueEnd] != closer) return null;
        }
        else if (boundary == Boundary.SpaceOnly)
        {
            // Only a value that fills the rest of its line: prose after it would mean the "value" is part of a sentence.
            int q = valueEnd;
            while (q < t.Length && t[q] == ' ') q++;
            if (q < t.Length && t[q] is not ('\n' or '\r' or '|' or '\t' or ',' or '、')) return null;
        }

        return new JpHit(start, valueEnd - start, bare, level, confidence, ResolutionEvidence.C);
    }

    private static JpHit? ReadLatin(string text, int start, RiskLevel level, DetectionConfidence confidence, Boundary boundary, char closer)
    {
        int pos = start;
        int tokens = 0;
        int end = start;
        while (tokens < 3 && pos < text.Length && IsUpperAscii(text[pos]))
        {
            int tokenEnd = pos + 1;
            while (tokenEnd < text.Length && tokenEnd - pos <= 21 && (IsAsciiLetter(text[tokenEnd]) || text[tokenEnd] is '\'' or '’' or '-')) tokenEnd++;
            if (tokenEnd - pos < 2) break;

            tokens++;
            end = tokenEnd;
            if (tokenEnd < text.Length && text[tokenEnd] == ' ') pos = tokenEnd + 1;
            else break;
        }

        if (tokens < 2) return null;
        if (boundary == Boundary.Bracket && (end >= text.Length || text[end] != closer)) return null;
        string canonical = string.Concat(text.AsSpan(start, end - start).ToString().Where(ch => ch != ' '));
        return new JpHit(start, end - start, canonical, level, confidence, ResolutionEvidence.C);
    }

    // Name characters from <start>, at most MaxTokenChars + 1 (the caller refuses a longer run).
    private static int ReadToken(string t, int start, out int runes)
    {
        int i = start;
        runes = 0;
        while (i < t.Length && runes <= MaxTokenChars)
        {
            int cp = JpChars.At(t, i, out int len);
            if (!JpChars.IsNameChar(cp)) break;
            i += len;
            runes++;
        }

        return i;
    }

    private static bool IsNameCharAt(string t, int i) => JpChars.IsNameChar(JpChars.At(t, i, out _));

    private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsUpperAscii(char c) => c >= 'A' && c <= 'Z';
}
