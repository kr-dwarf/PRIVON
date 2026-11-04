using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;

namespace Privon.JpProductIntegration;

// PRIVON 0.4.1 (041-JP-WP01) -- the Japanese detection cores. Pure functions over the NORMALIZED text (the shared normalizer folds full-width digits to
// ASCII digits 1:1, so a span found here maps straight back to the original characters) that return spans and canonical values; the IDetector classes
// in JpCandidateDetectors.cs turn them into product candidates.
//
// DESIGN RULES (all enforced by tests, none by convention):
//   * A bare run of digits is NEVER a Japanese identifier. My Number, passport, driver's licence, residence card and bank account are recognised only
//     next to a Japanese label AND in the exact shape the official source gives; My Number must also pass the check-digit rule of the Soumu-sho order.
//   * Every pattern is bounded (no unbounded nesting) and runs under a match timeout; a timeout propagates as an exception, so a scan that could not
//     finish is never reported as a scan with nothing found.
//   * No core reads settings, storage, the clock or the network.
//
// OFFICIAL BASIS (see docs/japan-pack.md for the full table):
//   My Number    -- Act on the Use of Numbers ... (Act No. 27 of 2013) and Soumu-sho order No. 85 of 2014, art. 5: 11 digits + 1 check digit, Qn = n+1 (1..6)
//                   / n-5 (7..11), remainder <= 1 gives 0.
//   passport / driver's licence / My Number / residence code -- listed as "individual identification codes" (kojin-shikibetsu-fugo) in the Cabinet Order
//                   for the Act on the Protection of Personal Information, art. 1.
//   phone        -- Soumu-sho telecommunications numbering plan: 070/080/090 and 050 are 11 digits, fixed-line numbers are 10 digits, 060 added 2024-12.
//   residence card number -- Immigration Services Agency specimen: 2 letters + 8 digits + 2 letters.
//   bank account -- Zengin transfer format: 7-digit account number.
internal static class JpPatterns
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    public const RegexOptions Options = RegexOptions.Compiled | RegexOptions.CultureInvariant;
    public const RegexOptions IgnoreCaseOptions = Options | RegexOptions.IgnoreCase;

    /// <summary>One hyphen-like character: ASCII hyphen, U+2010..2015, minus sign U+2212, full-width hyphen-minus U+FF0D, prolonged sound mark U+30FC.</summary>
    public const string Hy = @"[\-‐-―−－ー]";

    /// <summary>One blank: a space or the ideographic space. A line break is never a blank.</summary>
    public const string Blank = @"[ 　]";

    /// <summary>One group separator inside a number: a blank or a hyphen-like character.</summary>
    public const string Sep = @"(?:[ 　]|[\-‐-―−－ー])";

    /// <summary>After a label: blanks, at most one separator or subject particle, blanks. The value must START right after it.</summary>
    public const string Gap = @"[ 　]*(?:[:：=＝#＃]|は|が)?[ 　]*";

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

/// <summary>One finding in the normalized text. The detector maps it to a raw span; the core never sees the raw text.</summary>
internal readonly record struct JpHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence);

/// <summary>My Number (kojin bango): the official check-digit rule plus the labelled-field scan.</summary>
public static class JpMyNumber
{
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:マイナンバー(?:カード)?|個人番号|(?<![A-Za-z])My[ 　]?Number)(?:番号)?" +
        @"(?:[ 　]*[（(][^）)\r\n]{1,10}[）)])?" + JpPatterns.Gap +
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
    // Japanese labels only: an English "Passport No." is shared with other countries whose numbers have the same 2 letters + 7 digits shape.
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:旅券(?:の)?(?:番号|ナンバー|No\.?)|パスポート(?:の)?(?:番号|ナンバー|No\.?))" + JpPatterns.Gap +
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
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:運転免許証(?:の)?(?:番号|ナンバー|No\.?)|運転免許(?:の)?番号|免許証(?:の)?(?:番号|ナンバー|No\.?)|免許(?:の)?番号)" + JpPatterns.Gap +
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
        @"(?:在留カード(?:の)?(?:番号|ナンバー|No\.?)?|(?<![A-Za-z])Residence[ 　]?Card(?:[ 　]?(?:No\.?|Number|#))?)" + JpPatterns.Gap +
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
    // "口座番号 1234567" and the very common transfer-instruction form "普通 1234567" / "当座: 1234567".
    private static readonly Regex Labelled = JpPatterns.Make(
        @"(?:(?:預金)?口座(?:番号|ナンバー|No\.?)" + JpPatterns.Gap + @"|(?:普通|当座|貯蓄)(?:預金)?[ 　]*[:：]?[ 　]*)" +
        @"(?<![0-9])(?<v>[0-9]{7})(?![0-9])", ignoreCase: true);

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

    // 070/080/090 and 050: 3 + 4 + 4 (11 digits). 060 is added by the 2024-12 numbering plan change and is followed by 1..9 (checked below).
    private static readonly Regex Mobile = JpPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + JpPatterns.Hy + @")(?<p>0[5789]0|060)(?<s1>" + JpPatterns.Sep + @"?)(?<m>[0-9]{4})(?<s2>" + JpPatterns.Sep + @"?)(?<l>[0-9]{4})(?![0-9])");

    private static readonly Regex International = JpPatterns.Make(
        @"(?<![0-9])[+＋]81" + JpPatterns.Sep + @"?(?:\(0\)" + JpPatterns.Sep + @"?)?(?<n>[1-9](?:" + JpPatterns.Sep + @"?[0-9]){8,9})(?![0-9])");

    // 0A-BBBB-CCCC, 0AB-CCC-DDDD, 0ABC-DD-EEEE, 0ABCD-E-FFFF: area code + exchange are 6 digits, subscriber 4. Hyphens only (no spaces).
    private static readonly Regex Landline = JpPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + JpPatterns.Hy + @")(?<a>0[1-9][0-9]{0,3})" + JpPatterns.Hy + @"(?<b>[0-9]{1,4})" + JpPatterns.Hy + @"(?<c>[0-9]{4})(?![0-9])");

    private static readonly Regex LandlineParen = JpPatterns.Make(
        @"(?<![0-9])[（(](?<a>0[1-9][0-9]{0,3})[）)][ 　]?(?<b>[0-9]{1,4})(?:" + JpPatterns.Hy + @"|[ 　])(?<c>[0-9]{4})(?![0-9])");

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();

        bool Claimed(int start, int length) => hits.Any(h => start < h.Start + h.Length && h.Start < start + length);

        void Add(int start, int length, string canonical)
        {
            if (!Claimed(start, length))
                hits.Add(new JpHit(start, length, canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S));
        }

        foreach (Match m in Mobile.Matches(text))
        {
            string prefix = m.Groups["p"].Value;
            string mid = m.Groups["m"].Value;
            if (prefix == "060" && mid[0] == '0') continue;
            Add(m.Index, m.Length, prefix + mid + m.Groups["l"].Value);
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

            Add(m.Index, m.Length, "0" + digits);
        }

        foreach (Match m in Landline.Matches(text))
        {
            if (LandlineShapeOk(m)) Add(m.Index, m.Length, m.Groups["a"].Value + m.Groups["b"].Value + m.Groups["c"].Value);
        }

        foreach (Match m in LandlineParen.Matches(text))
        {
            if (LandlineShapeOk(m)) Add(m.Index, m.Length, m.Groups["a"].Value + m.Groups["b"].Value + m.Groups["c"].Value);
        }

        return hits;
    }

    private static bool LandlineShapeOk(Match m)
    {
        string a = m.Groups["a"].Value;
        string b = m.Groups["b"].Value;
        if (a.Length + b.Length != 6) return false;                                    // fixed-line numbers are 10 digits in all
        if (a.Length == 2 && a != "03" && a != "06") return false;                    // a two-digit area code (0A) exists only for 03 and 06
        return !IsServiceOrMobile(a);
    }

    private static bool IsServiceOrMobile(string digitsWithLeadingZero)
    {
        foreach (var p in ServicePrefixes)
        {
            if (digitsWithLeadingZero.StartsWith(p, StringComparison.Ordinal)) return true;
        }

        foreach (var p in MobilePrefixes)
        {
            if (digitsWithLeadingZero.Length == 3 ? digitsWithLeadingZero == p : false) return true;
        }

        return false;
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

    private const int MaxBody = 60;

    private static readonly Regex Prefecture = JpPatterns.Make("(?:" + string.Join("|", Prefectures) + ")");

    // A house-number element: "1丁目", "一番", "3号室", or hyphen-joined numbers "1-2-3". A kanji-numeral element directly followed by 町/区/村/市 is a
    // town name ("一番町"), not a number.
    private static readonly Regex Block = JpPatterns.Make(
        @"(?:[0-9]{1,4}|[一二三四五六七八九十百]{1,4})(?:丁目|番地|番|号室|号)(?![町区村市])(?:の[0-9]{1,4})*" +
        @"|[0-9]{1,4}(?:" + JpPatterns.Hy + @"[0-9]{1,4}){1,3}");

    private static readonly Regex Tail = JpPatterns.Make(
        @"\G[ 　](?:[^\s　、。，,；;|]{1,25}?(?:ビル|マンション|ハイツ|コーポ|アパート|レジデンス|タワー|荘)(?:[0-9]{1,4}(?:号室|号|階))?|[0-9]{1,4}(?:号室|号|階))");

    private static readonly Regex PostalBefore = JpPatterns.Make(
        @"(?:〒[ 　]*)?(?<![0-9])[0-9]{3}(?:" + JpPatterns.Hy + @")?[0-9]{4}[ 　]*$|〒[ 　]*$");

    public static IReadOnlyList<JpHit> Scan(string text)
    {
        var hits = new List<JpHit>();
        int resume = 0;

        foreach (Match pref in Prefecture.Matches(text))
        {
            if (pref.Index < resume) continue;

            int bodyStart = pref.Index + pref.Length;
            int bodyEnd = bodyStart;
            while (bodyEnd < text.Length && bodyEnd - bodyStart < MaxBody && IsBodyChar(text[bodyEnd])) bodyEnd++;

            var body = text.AsSpan(bodyStart, bodyEnd - bodyStart);
            int municipality = body.IndexOfAny("市区町村郡");
            if (municipality < 0) continue;

            // Every house-number element after the municipality designator, as long as they stay close together.
            int blockSearchFrom = bodyStart + municipality + 1;
            int addressEnd = -1;
            // Bounded to this candidate's body: scanning to the end of the text for every prefecture hit would make a long text quadratic.
            for (var b = Block.Match(text, blockSearchFrom, bodyEnd - blockSearchFrom); b.Success; b = b.NextMatch())
            {
                if (addressEnd >= 0 && b.Index - addressEnd > 12) break;
                if (addressEnd < 0 && b.Index - blockSearchFrom > 40) break;
                addressEnd = b.Index + b.Length;
            }

            if (addressEnd < 0) continue;

            var tail = Tail.Match(text, addressEnd);
            if (tail.Success) addressEnd += tail.Length;

            int start = pref.Index;
            int lookBack = Math.Min(start, 16);
            var postal = PostalBefore.Match(text.Substring(start - lookBack, lookBack));
            if (postal.Success && postal.Length > 0) start = start - lookBack + postal.Index;

            // Trailing blanks of the postal prefix belong to the gap, not to the value; the span starts at "〒" or the first postal digit.
            hits.Add(new JpHit(start, addressEnd - start, text.Substring(start, addressEnd - start), RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S));
            resume = addressEnd;
        }

        return hits;
    }

    private static bool IsBodyChar(char c) =>
        (c >= 'ぁ' && c <= 'ゖ') || (c >= 'ァ' && c <= 'ヺ') || c == 'ー' || c == '・'
        || (c >= '一' && c <= '鿿') || c == '々' || c == '〇' || c == 'ヶ'
        || (c >= '0' && c <= '9') || c == '-' || (c >= '‐' && c <= '―') || c == '−' || c == '－';
}

internal static class JpNameCore
{
    private enum LabelKind { Specific, Reading, Generic, EnglishSpecific, EnglishGeneric }

    private static readonly Regex Label = JpPatterns.Make(
        @"(?<spec>氏[ 　]?名|お名前|ご氏名|フルネーム|本名|(?<![ぁ-ヿ一-鿿々])[姓名](?=[ 　]*[:：=＝]))" +
        @"|(?<read>ふりがな|フリガナ|ヨミガナ|よみがな|読み仮名)" +
        @"|(?<gen>名前)" +
        @"|(?<![A-Za-z])(?<espec>Full[ ]?Name|Family[ ]?Name|Given[ ]?Name|First[ ]?Name|Last[ ]?Name|Surname)(?=[ 　]*[:：=＝])" +
        @"|(?<![A-Za-z])(?<egen>Name)(?=[ 　]*[:：=＝])", ignoreCase: true);

    private static readonly Regex GapAfterLabel = JpPatterns.Make(@"\G[ 　]*(?<sep>[:：=＝]|は|が)?[ 　]*");

    private static readonly string[] CopulaSuffixes =
    [
        "でございます", "と申します", "と言います", "といいます", "になります", "でした", "ですが", "です", "ます", "さま", "さん", "ちゃん", "くん",
        "様", "殿", "君", "と", "を", "に", "で", "は", "が", "の",
    ];

    private const int MaxTokenChars = 12;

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

            var gap = GapAfterLabel.Match(text, label.Index + label.Length);
            int valueStart = gap.Index + gap.Length;
            bool explicitSeparator = gap.Groups["sep"].Success && gap.Groups["sep"].Value is not ("は" or "が");

            // The English labels are only read with a real separator, as the lookahead above already requires.
            var hit = ReadValue(text, valueStart, kind, explicitSeparator);
            if (hit is null) continue;

            hits.Add(hit.Value);
            resume = hit.Value.Start + hit.Value.Length;
        }

        return hits;
    }

    private static JpHit? ReadValue(string text, int start, LabelKind kind, bool explicitSeparator)
    {
        if (start >= text.Length) return null;

        bool generic = kind is LabelKind.Generic or LabelKind.EnglishGeneric;
        var level = generic ? RiskLevel.Level1 : RiskLevel.Level2;
        var confidence = generic ? DetectionConfidence.Medium : DetectionConfidence.High;

        if (IsAsciiLetter(text[start]))
        {
            // Latin-script names are read only after a Japanese specific label (氏名: Taro Yamada). After an English or generic label they belong to
            // the U.S. pack's rules, not this one.
            if (kind is not (LabelKind.Specific or LabelKind.Reading)) return null;
            return ReadLatin(text, start, level, confidence);
        }

        int end = ReadJapaneseToken(text, start);
        if (end == start) return null;

        int tokenEnd = end;
        // One optional blank, then a second token (family name + given name).
        if (end < text.Length && (text[end] == ' ' || text[end] == '　') && end + 1 < text.Length && IsJapaneseNameChar(text[end + 1]))
        {
            int second = ReadJapaneseToken(text, end + 1);
            if (second > end + 1) tokenEnd = second;
        }

        int valueEnd = tokenEnd;
        bool stripped = false;
        foreach (var suffix in CopulaSuffixes)
        {
            // After an explicit separator the field is structured ("氏名：ゆうと"): a single trailing hiragana is part of the name, not a particle.
            if (suffix.Length == 1 && explicitSeparator) continue;

            if (valueEnd - start > suffix.Length && string.CompareOrdinal(text, valueEnd - suffix.Length, suffix, 0, suffix.Length) == 0)
            {
                valueEnd -= suffix.Length;
                stripped = true;
                // "と申します" is stripped as a whole (it is listed before "と"); a second pass would be a guess, so stop here.
                break;
            }
        }

        // The value must still be a plausible name: at least two characters, and some kanji or katakana (a hiragana-only run is read only under a
        // reading label, or when it stands alone after an explicit separator -- never when prose follows it).
        int letters = 0;
        bool hasKanjiOrKatakana = false;
        bool hasHiragana = false;
        for (int i = start; i < valueEnd; i++)
        {
            char c = text[i];
            if (c == ' ' || c == '　') continue;
            letters++;
            if (IsKanji(c) || IsKatakana(c)) hasKanjiOrKatakana = true;
            else if (IsHiragana(c)) hasHiragana = true;
        }

        if (letters < 2) return null;

        // A value that is nothing but a copula or an honorific ("氏名：です") is prose, not a name.
        string bare = string.Concat(text.Substring(start, valueEnd - start).Where(ch => ch != ' ' && ch != '　'));
        if (Array.IndexOf(CopulaSuffixes, bare) >= 0) return null;

        if (!hasKanjiOrKatakana)
        {
            bool allowed = hasHiragana && (kind == LabelKind.Reading || (explicitSeparator && !stripped));
            if (!allowed) return null;
        }

        string canonical = string.Concat(text.Substring(start, valueEnd - start).Where(ch => ch != ' ' && ch != '　'));
        return new JpHit(start, valueEnd - start, canonical, level, confidence, ResolutionEvidence.C);
    }

    private static JpHit? ReadLatin(string text, int start, RiskLevel level, DetectionConfidence confidence)
    {
        int pos = start;
        int tokens = 0;
        int end = start;
        while (tokens < 3 && pos < text.Length && IsAsciiLetter(text[pos]) && char.IsUpper(text[pos]))
        {
            int tokenEnd = pos + 1;
            while (tokenEnd < text.Length && tokenEnd - pos <= 21 && (IsAsciiLetter(text[tokenEnd]) || text[tokenEnd] is '\'' or '’' or '-')) tokenEnd++;
            if (tokenEnd - pos < 2) break;

            tokens++;
            end = tokenEnd;
            if (tokenEnd < text.Length && (text[tokenEnd] == ' ' || text[tokenEnd] == '　')) pos = tokenEnd + 1;
            else break;
        }

        if (tokens < 2) return null;
        string canonical = string.Concat(text.Substring(start, end - start).Where(ch => ch != ' ' && ch != '　'));
        return new JpHit(start, end - start, canonical, level, confidence, ResolutionEvidence.C);
    }

    private static int ReadJapaneseToken(string text, int start)
    {
        int end = start;
        while (end < text.Length && end - start < MaxTokenChars && IsJapaneseNameChar(text[end])) end++;
        return end;
    }

    private static bool IsAsciiLetter(char c) => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z');

    private static bool IsKanji(char c) => (c >= '一' && c <= '鿿') || c == '々' || c == '〇';

    private static bool IsHiragana(char c) => c >= 'ぁ' && c <= 'ゖ';

    private static bool IsKatakana(char c) => (c >= 'ァ' && c <= 'ヺ') || c == 'ー';

    private static bool IsJapaneseNameChar(char c) => IsKanji(c) || IsHiragana(c) || IsKatakana(c);
}
