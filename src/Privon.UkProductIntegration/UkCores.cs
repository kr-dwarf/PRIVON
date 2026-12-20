using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.UkProductIntegration;

// PRIVON 0.4.2 (042-UK-WP01) -- the United Kingdom detection cores. Pure functions over the RAW text that return spans in raw UTF-16 coordinates (this pack does no
// folding: every identifier below is written with ASCII letters and digits, so a span can never split a surrogate pair and needs no position map). Nothing here reads
// settings, storage, the clock or the network, and no third-party data (Royal Mail PAF, Ofcom number lists, Pay.UK modulus tables) is embedded.
//
// DESIGN RULES (enforced by tests, not by convention):
//   * A bare run of digits is never a UK identifier. NHS number, CHI number, UTR, passport, the Northern Ireland licence number and account numbers need a label next to
//     them. Identifiers whose OFFICIAL shape is distinctive on its own (NINO with its prefix rules, the 16-character GB driving licence with a valid birth-date part, a GB
//     IBAN with a valid mod-97 check, a +44 / 07 number) are also found without a label, at a lower level where the shape alone is weaker evidence.
//   * Every pattern is bounded (no unbounded blank runs or line breaks) and the matching is linear. A match timeout stays as the last line of defence: an exception from
//     a detector fails the WHOLE scan (Korean and Global protection included), so a detector never throws on hostile input and never catches what a core throws.
//   * Canonical values are valid Unicode scalar sequences (an unpaired surrogate becomes U+FFFD in the canonical value only; the raw span is untouched).
//
// OFFICIAL BASIS AND ITS LIMITS: see docs/uk-pack.md (what was read from a primary page, what could not be retrieved, and what is therefore implemented as
// "label-required shape" rather than as a verified rule).
internal static class UkPatterns
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    // Not RegexOptions.Compiled (0.4.7): compiling every expression of a pack to IL at its first use cost seconds of CPU at the first protection after a country is switched on; the interpreter builds at once and is fast enough for clipboard-sized text.
    public const RegexOptions Options = RegexOptions.CultureInvariant;

    /// <summary>One blank inside a number: a space, a no-break space or a narrow no-break space.</summary>
    public const string Blank = @"[ \u00A0\u202F]";

    /// <summary>One hyphen-like character: ASCII hyphen, U+2010..2015, minus sign U+2212.</summary>
    public const string Hy = @"[\-\u2010-\u2015\u2212]";

    /// <summary>One group separator inside a number: a blank or a hyphen-like character.</summary>
    public const string Sep = "(?:" + Blank + "|" + Hy + ")";

    public const string Before = @"(?<![\p{L}\p{N}])";

    public const string After = @"(?![\p{L}\p{N}])";

    private const string Line = @"(?:\r?\n[ \t|]{0,6})?";

    private const string Colon = @"(?:[:=#|,]|[\u2013\u2014\-])";

    /// <summary>After a label whose wording already says "number": up to 6 blanks, or blanks + one separator + blanks; then at most ONE line break. All bounded.</summary>
    public const string GapOpt = @"(?:[ \t\u00A0]{0,6}|[ \t\u00A0]{0,6}" + Colon + @"[ \t\u00A0]{0,6})" + Line;

    /// <summary>After a SHORT label: a real separator is required (a separator character, a tab, or a line break); a blank alone is not enough.</summary>
    public const string GapReq =
        @"(?:[ \t\u00A0]{0,6}" + Colon + @"[ \t\u00A0]{0,6}" + Line + @"|[ ]{0,6}\t[ \t]{0,6}" + Line + @"|[ \t]{0,6}\r?\n[ \t|]{0,6})";

    // Not RegexOptions.Compiled (0.4.7): see the note on Options above.
    public static Regex Make(string pattern, bool ignoreCase = false) =>
        new(pattern, ignoreCase ? Options | RegexOptions.IgnoreCase : Options, Timeout);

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

    /// <summary>Upper-case ASCII letters and digits only (blanks and hyphens removed).</summary>
    public static string Compact(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if ((c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z')) sb.Append(c);
            else if (c >= 'a' && c <= 'z') sb.Append((char)(c - 32));
        }

        return sb.ToString();
    }

    /// <summary>A canonical value that is always a valid Unicode scalar sequence (an unpaired surrogate becomes U+FFFD). It never moves or shortens a raw span.</summary>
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
                sb.Append('\uFFFD');
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString() ?? value;
    }
}

internal readonly record struct UkHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence)
{
    /// <summary>Position, length and classification only: the canonical value is personal data and is never printed.</summary>
    public override string ToString() => $"UkHit {{ Start = {Start}, Length = {Length}, Level = {Level} }}";
}

/// <summary>Shared helper: drops a later hit that overlaps an earlier one (hits are produced strongest-first), then returns the rest in position order.</summary>
internal static class UkHits
{
    public static IReadOnlyList<UkHit> Merge(List<UkHit> strongestFirst)
    {
        var kept = new List<UkHit>(strongestFirst.Count);
        foreach (var hit in strongestFirst)
        {
            bool overlaps = false;
            foreach (var k in kept)
            {
                if (hit.Start < k.Start + k.Length && k.Start < hit.Start + hit.Length) { overlaps = true; break; }
            }

            if (!overlaps) kept.Add(hit);
        }

        kept.Sort((a, b) => a.Start.CompareTo(b.Start));
        return kept;
    }
}

/// <summary>
/// National Insurance number. Official basis (read 2026-12-10): HMRC National Insurance Manual NIM39110 -- 2 letters, 6 digits and a final letter that is always
/// A, B, C or D; D, F, I, Q, U and V are never used in a prefix, O is never the second letter, and the prefixes BG, GB, KN, NK, NT, TN and ZZ are not used.
/// There is no check digit.
/// </summary>
public static class UkNino
{
    private const string Value =
        @"[ABCEGHJKLMNOPRSTWXYZ][ABCEGHJKLMNPRSTWXYZ](?:" + UkPatterns.Blank + @"?[0-9]{2}){3}" + UkPatterns.Blank + @"?[A-D]";

    private static readonly Regex Labelled = UkPatterns.Make(
        UkPatterns.Before + @"(?:national[ ]insurance(?:[ ](?:number|no\.?))?|nino|ni[ ](?:number|no\.?|num))" + UkPatterns.GapOpt +
        UkPatterns.Before + "(?<v>" + Value + ")" + UkPatterns.After, ignoreCase: true);

    // A bare (unlabelled) shape must stand alone: glued to letters, digits, an underscore, a hyphen, a slash or an at-sign it is part of some other token (a SKU, a path, an address).
    private static readonly Regex Bare = UkPatterns.Make(@"(?<![\p{L}\p{N}_\-/@])(?<v>" + Value + @")(?![\p{L}\p{N}_\-/@])", ignoreCase: true);

    private static readonly string[] ExcludedPrefixes = ["BG", "GB", "KN", "NK", "NT", "TN", "ZZ"];

    /// <summary>True when <paramref name="compact"/> (8 letters/digits plus suffix, no blanks) follows the NIM39110 prefix and suffix rules.</summary>
    public static bool IsValid(string? compact)
    {
        if (compact is null || compact.Length != 9) return false;
        string p = compact[..2].ToUpperInvariant();
        if (p[0] is 'D' or 'F' or 'I' or 'Q' or 'U' or 'V') return false;
        if (p[1] is 'D' or 'F' or 'I' or 'Q' or 'U' or 'V' or 'O') return false;
        if (!(p[0] >= 'A' && p[0] <= 'Z' && p[1] >= 'A' && p[1] <= 'Z')) return false;
        if (Array.IndexOf(ExcludedPrefixes, p) >= 0) return false;
        for (int i = 2; i < 8; i++)
        {
            if (compact[i] < '0' || compact[i] > '9') return false;
        }

        char s = char.ToUpperInvariant(compact[8]);
        return s is >= 'A' and <= 'D';
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            string c = UkPatterns.Compact(v.Value);
            if (IsValid(c)) hits.Add(new UkHit(v.Index, v.Length, c, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        foreach (Match m in Bare.Matches(text))
        {
            var v = m.Groups["v"];
            string c = UkPatterns.Compact(v.Value);
            if (IsValid(c)) hits.Add(new UkHit(v.Index, v.Length, c, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.S));
        }

        return UkHits.Merge(hits);
    }
}

/// <summary>
/// NHS number (England, Wales, Isle of Man) and the Northern Ireland Health and Care number: 10 digits (nhs.uk, read 2026-12-10, writes them in 3-3-4 groups) with a
/// modulus-11 check digit (NHS Data Dictionary; that page could not be retrieved by an automated reader, so the rule is verified here against the synthetic test
/// numbers in the tests rather than against the primary text). A label is required.
/// </summary>
public static class UkNhsNumber
{
    private const string Value = "[0-9]{3}" + UkPatterns.Sep + "?[0-9]{3}" + UkPatterns.Sep + "?[0-9]{4}";

    private const string Long = @"(?:NHS|H&C|HSC)(?:[ ](?:number|no\.?|num|id|#)|[ ]?#)|health[ ](?:and|&)[ ]care[ ](?:number|no\.?|num)";

    private static readonly Regex Labelled = UkPatterns.Make(
        UkPatterns.Before + @"(?:" + Long + ")" + UkPatterns.GapOpt + UkPatterns.Before + "(?<v>" + Value + ")" + UkPatterns.After + "|" +
        UkPatterns.Before + @"(?:NHS|H&C)" + UkPatterns.GapReq + UkPatterns.Before + "(?<v>" + Value + ")" + UkPatterns.After, ignoreCase: true);

    /// <summary>True when <paramref name="tenDigits"/> is 10 ASCII digits and the tenth is the modulus-11 check digit of the first nine (weights 10..2; 11 becomes 0; 10 is never valid).</summary>
    public static bool IsValid(string? tenDigits)
    {
        if (tenDigits is null || tenDigits.Length != 10) return false;
        foreach (char c in tenDigits)
        {
            if (c < '0' || c > '9') return false;
        }

        int sum = 0;
        for (int i = 0; i < 9; i++) sum += (tenDigits[i] - '0') * (10 - i);
        int check = 11 - (sum % 11);
        if (check == 11) check = 0;
        if (check == 10) return false;
        return check == tenDigits[9] - '0';
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            if (!v.Success) continue;
            string digits = UkPatterns.Digits(v.Value);
            if (IsValid(digits)) hits.Add(new UkHit(v.Index, v.Length, digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        return hits;
    }
}

/// <summary>
/// Scottish CHI number (Public Health Scotland, <c>phsmethods::chi_check</c> and the CHI-operations article, read 2026-12-10): 10 digits, the first six a date of birth in DDMMYY
/// form, the ninth odd for male / even for female, the tenth a check digit. The check is the NHS-style modulus 11 (weights 10..2 on the first nine digits, 11 minus the remainder,
/// 11 becomes 0) and, from August 2026, a CHI is also valid when its ten digits pass the Luhn (modulus 10) check. A label is required.
/// </summary>
public static class UkChiNumber
{
    private static readonly Regex Labelled = UkPatterns.Make(
        UkPatterns.Before + @"(?:CHI(?:[ ](?:number|no\.?|num))|community[ ]health[ ]index(?:[ ](?:number|no\.?))?)" + UkPatterns.GapOpt +
        UkPatterns.Before + "(?<v>[0-9]{10})" + UkPatterns.After + "|" +
        UkPatterns.Before + @"CHI" + UkPatterns.GapReq + UkPatterns.Before + "(?<v>[0-9]{10})" + UkPatterns.After, ignoreCase: true);

    /// <summary>True when the tenth digit is the modulus-11 check digit of the first nine (never valid when the remainder rule yields 10).</summary>
    public static bool PassesMod11(string? tenDigits) => UkNhsNumber.IsValid(tenDigits);

    /// <summary>True when the ten digits pass the Luhn (modulus 10) check that CHI numbers may use from August 2026.</summary>
    public static bool PassesMod10(string? tenDigits)
    {
        if (tenDigits is null || tenDigits.Length != 10) return false;
        int sum = 0;
        for (int i = 0; i < 10; i++)
        {
            char c = tenDigits[9 - i];
            if (c < '0' || c > '9') return false;
            int d = c - '0';
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }

        return sum % 10 == 0;
    }

    /// <summary>True when the ten digits are a CHI number: a real day/month in the first six and a check digit that passes modulus 11 or modulus 10.</summary>
    public static bool IsValid(string? tenDigits) => HasValidDatePrefix(tenDigits) && (PassesMod11(tenDigits) || PassesMod10(tenDigits));

    public static bool HasValidDatePrefix(string? tenDigits)
    {
        if (tenDigits is null || tenDigits.Length != 10) return false;
        foreach (char c in tenDigits)
        {
            if (c < '0' || c > '9') return false;
        }

        int day = (tenDigits[0] - '0') * 10 + (tenDigits[1] - '0');
        int month = (tenDigits[2] - '0') * 10 + (tenDigits[3] - '0');
        if (month is < 1 or > 12) return false;
        int max = month == 2 ? 29 : month is 4 or 6 or 9 or 11 ? 30 : 31;
        return day >= 1 && day <= max;
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            if (!v.Success) continue;
            if (IsValid(v.Value)) hits.Add(new UkHit(v.Index, v.Length, v.Value, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        return hits;
    }
}

/// <summary>
/// Unique Taxpayer Reference: "a 10-digit number" (GOV.UK, Find your UTR number, read 2026-12-10). No check digit is documented on that page and none is applied. A
/// label is required.
/// </summary>
public static class UkUtr
{
    private static readonly Regex Labelled = UkPatterns.Make(
        UkPatterns.Before + @"(?:UTR(?:[ ](?:number|no\.?|num))?|unique[ ]taxpayer[ ]reference(?:[ ](?:number|no\.?))?|tax[ ]reference(?:[ ](?:number|no\.?))?)" +
        UkPatterns.GapOpt + UkPatterns.Before + "(?<v>[0-9]{5}" + UkPatterns.Blank + "?[0-9]{5})" + UkPatterns.After, ignoreCase: true);

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new UkHit(v.Index, v.Length, UkPatterns.Digits(v.Value), RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        return hits;
    }
}

/// <summary>
/// UK passport number: "9 digits, printed on page 1" (HM Passport Office, Basic passport checks, read 2026-12-10). No check digit is documented. A label is required.
/// A generic "passport number" label is accepted too (the same 9-digit shape exists in other countries' passports; with the United States pack on, both packs may
/// find the same span and the shared resolver keeps one).
/// </summary>
public static class UkPassport
{
    private static readonly Regex Labelled = UkPatterns.Make(
        UkPatterns.Before + @"(?:(?<uk>(?:UK|British|GB|GBR)[ ])?passport[ ](?:number|no\.?|num|#)" + UkPatterns.GapOpt + "|" +
        @"(?<uk>(?:UK|British|GB|GBR)[ ])passport" + UkPatterns.GapOpt + "|" + @"passport" + UkPatterns.GapReq + ")" +
        UkPatterns.Before + "(?<v>[0-9]{9})" + UkPatterns.After, ignoreCase: true);

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            bool uk = m.Groups["uk"].Success;
            hits.Add(new UkHit(v.Index, v.Length, v.Value, RiskLevel.Level3, uk ? DetectionConfidence.High : DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        return hits;
    }
}

/// <summary>
/// Driving licence number. Great Britain: "the 16 characters shown on your licence, for example ABCDE123456AB9QZ" (GOV.UK ADI online services user guide, read 2026-12-10) --
/// five letters, six digits, two letters, a digit and two letters. The date-of-birth meaning of the middle digits (month, +50 for women, day) and the 9-padding of a short
/// surname are the widely documented DVLA layout, NOT stated on that page (the official example itself is not a real date). Northern Ireland: "your unique eight digit NI driver
/// number" (nidirect, read 2026-12-10). Policy (Controller, 2026-12-10): next to a label the official shape alone is enough (Level 3); WITHOUT a label a GB number must also have
/// the documented date structure and is only Level 1 (the user is asked) until false positives have been measured; an 8-digit NI number needs a label.
/// </summary>
public static class UkDrivingLicence
{
    private static readonly Regex Gb = UkPatterns.Make(
        UkPatterns.Before + @"(?<v>[A-Z9]{5}[ ]?[0-9]{6}[ ]?[A-Z9]{2}[0-9][A-Z]{2})" + UkPatterns.After, ignoreCase: true);

    private static readonly Regex GbLabelled = UkPatterns.Make(
        UkPatterns.Before + @"(?:driving[ ]licen[cs]e(?:[ ](?:number|no\.?))?|driver[ ](?:number|no\.?)|DL[ ](?:number|no\.?))" + UkPatterns.GapOpt +
        UkPatterns.Before + @"(?<v>[A-Z9]{5}[ ]?[0-9]{6}[ ]?[A-Z9]{2}[0-9][A-Z]{2})" + UkPatterns.After, ignoreCase: true);

    /// <summary>The official shape only (letters/9, 6 digits, 2 letters/9, a digit, 2 letters), as the GOV.UK example shows it.</summary>
    public static bool HasOfficialShape(string? sixteen)
    {
        if (sixteen is null || sixteen.Length != 16) return false;
        string s = sixteen.ToUpperInvariant();
        for (int i = 0; i < 16; i++)
        {
            char c = s[i];
            bool letter = c >= 'A' && c <= 'Z';
            bool digit = c >= '0' && c <= '9';
            bool ok = i switch { < 5 => letter || c == '9', < 11 => digit, < 13 => letter || c == '9', 13 => digit, _ => letter };
            if (!ok) return false;
        }

        return true;
    }

    private static readonly Regex Ni = UkPatterns.Make(
        UkPatterns.Before + @"(?:driving[ ]licen[cs]e|driver)[ ](?:number|no\.?)" + UkPatterns.GapOpt + UkPatterns.Before + "(?<v>[0-9]{8})" + UkPatterns.After, ignoreCase: true);

    /// <summary>True when <paramref name="sixteen"/> (letters/digits, no blanks) has the GB layout with a real month (01-12 or 51-62) and day (01-31).</summary>
    public static bool IsValidGb(string? sixteen)
    {
        if (sixteen is null || sixteen.Length != 16) return false;
        string s = sixteen.ToUpperInvariant();
        if (s[0] < 'A' || s[0] > 'Z') return false;
        bool padded = false;
        for (int i = 0; i < 5; i++)
        {
            char c = s[i];
            if (c == '9') padded = true;
            else if (c >= 'A' && c <= 'Z') { if (padded) return false; }
            else return false;
        }

        for (int i = 5; i < 11; i++)
        {
            if (s[i] < '0' || s[i] > '9') return false;
        }

        int month = (s[6] - '0') * 10 + (s[7] - '0');
        int day = (s[8] - '0') * 10 + (s[9] - '0');
        if (!((month >= 1 && month <= 12) || (month >= 51 && month <= 62))) return false;
        if (day < 1 || day > 31) return false;
        if (s[11] < 'A' || s[11] > 'Z') return false;                    // first initial is always a letter
        if (!((s[12] >= 'A' && s[12] <= 'Z') || s[12] == '9')) return false;
        if (s[13] < '0' || s[13] > '9') return false;
        return s[14] >= 'A' && s[14] <= 'Z' && s[15] >= 'A' && s[15] <= 'Z';
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in GbLabelled.Matches(text))
        {
            var v = m.Groups["v"];
            string c = UkPatterns.Compact(v.Value);
            if (HasOfficialShape(c)) hits.Add(new UkHit(v.Index, v.Length, c, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        foreach (Match m in Ni.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new UkHit(v.Index, v.Length, v.Value, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        foreach (Match m in Gb.Matches(text))
        {
            var v = m.Groups["v"];
            string c = UkPatterns.Compact(v.Value);
            // Level 1 + Medium confidence = NeedsDecision: the user is asked. (Level 1 + Low would be a Bypass: nothing asked, nothing protected.)
            if (IsValidGb(c)) hits.Add(new UkHit(v.Index, v.Length, c, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S));
        }

        return UkHits.Merge(hits);
    }
}

/// <summary>
/// Bank account: a labelled 8-digit account number, a labelled sort code (6 digits), a hyphenated sort code followed by an 8-digit account number, and a GB IBAN with a
/// valid ISO 13616 mod-97 check. The Pay.UK modulus-checking tables (third-party data) are NOT embedded and no modulus check is applied to sort code + account number.
/// </summary>
public static class UkBankAccount
{
    private static readonly Regex Account = UkPatterns.Make(
        UkPatterns.Before + @"(?:(?:bank[ ])?account|a/c|acc|acct)[ ](?:number|no\.?|num)" + UkPatterns.GapOpt + UkPatterns.Before + "(?<v>[0-9]{8})" + UkPatterns.After, ignoreCase: true);

    private static readonly Regex SortCode = UkPatterns.Make(
        UkPatterns.Before + @"sort[ ]?code" + UkPatterns.GapOpt + UkPatterns.Before + "(?<v>[0-9]{2}" + UkPatterns.Sep + "?[0-9]{2}" + UkPatterns.Sep + "?[0-9]{2})" + UkPatterns.After, ignoreCase: true);

    private static readonly Regex Pair = UkPatterns.Make(
        UkPatterns.Before + "(?<v>[0-9]{2}" + UkPatterns.Hy + "[0-9]{2}" + UkPatterns.Hy + "[0-9]{2}(?:[ \\t]{1,3}|[ \\t]{0,2}[,/][ \\t]{0,2})[0-9]{8})" + UkPatterns.After);

    private static readonly Regex Iban = UkPatterns.Make(
        UkPatterns.Before + "(?<v>GB[0-9]{2}" + UkPatterns.Blank + "?[A-Z]{4}(?:" + UkPatterns.Blank + "?[0-9]{4}){3}" + UkPatterns.Blank + "?[0-9]{2})" + UkPatterns.After, ignoreCase: true);

    /// <summary>ISO 13616 mod-97: the first four characters move to the end, letters become 10..35, and the number mod 97 must be 1.</summary>
    public static bool IsValidIban(string? compact)
    {
        if (compact is null || compact.Length != 22 || !compact.StartsWith("GB", StringComparison.Ordinal)) return false;
        string s = compact.Substring(4) + compact.Substring(0, 4);
        int rem = 0;
        foreach (char c in s)
        {
            if (c >= '0' && c <= '9') rem = (rem * 10 + (c - '0')) % 97;
            else if (c >= 'A' && c <= 'Z')
            {
                int n = c - 'A' + 10;
                rem = (rem * 100 + n) % 97;
            }
            else return false;
        }

        return rem == 1;
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Iban.Matches(text))
        {
            var v = m.Groups["v"];
            string c = UkPatterns.Compact(v.Value);
            if (IsValidIban(c)) hits.Add(new UkHit(v.Index, v.Length, c, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        foreach (Match m in Pair.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new UkHit(v.Index, v.Length, UkPatterns.Digits(v.Value), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.S));
        }

        foreach (Match m in Account.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new UkHit(v.Index, v.Length, v.Value, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
        }

        foreach (Match m in SortCode.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new UkHit(v.Index, v.Length, UkPatterns.Digits(v.Value), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        return UkHits.Merge(hits);
    }
}

/// <summary>
/// UK telephone numbers. The mobile ranges (071-075, 077-079) follow Ofcom's numbering data (second reading, see docs/uk-pack.md); the other rules are the structural ones
/// that are stable and widely documented. Found: mobile 07 + 9 digits (070 personal numbering and 076 pagers excluded), geographic 01/02 and non-geographic 03 numbers of
/// 11 digits (some 01 numbers have 10), and the +44 / 0044 forms. Geographic and 03 numbers must be written with a separator or sit next to a phone label; a contiguous
/// 11-digit run is only read when it is a mobile number. Freephone, premium-rate and other service numbers (08, 09) identify organisations, not people, and are not read.
/// DATES AND TIMES. A number candidate (exact length, prefix and boundaries as above) is found first, on the raw text, and then judged against the written dates and times it
/// overlaps, in this order:
///   1. It may not start inside one, or stop in the middle of one. One exception: when only a four-digit YEAR is left outside, and the day and month are the number's own last
///      four digits, the year is a year after the number ("020 7946 01 23 2026") -- with blank-separated day and month, or behind a phone label.
///   2. It may not start with a date. It may start with a clock time ("01.21 234 5678") only when no whole number stands after that time and, without a phone label, no other
///      date or time is inside it.
///   3. Further in, a clock time is part of the number ("020 7946 01.23"). A date (two- or four-digit year) is part of it behind a phone label, or in a three-digit 02x
///      number, whose eight remaining digits are written in groups that can look like a date ("020 30 10 2045"); after any other prefix it is a field of its own
///      ("012 01-12-2026").
/// A phone label is the list the labelled contiguous rule already uses, directly before the number; "+44" and "0044" count as one. Nothing else in the text is affected.
/// </summary>
public static class UkPhone
{
    // One pattern per exact length, longest first: a number followed by another short group ("... 9:30", "... 2 people") is still that number, and a shorter
    // reading stays available when the longer one has to be refused.
    private static readonly Regex[] International = [InternationalOf(10), InternationalOf(9)];

    private static readonly Regex[] National =
    [
        UkPatterns.Make(@"(?<![\p{L}\p{N}+])(?<v>0[1-37](?:[ \-.]?[0-9]){9})" + UkPatterns.After),
        UkPatterns.Make(@"(?<![\p{L}\p{N}+])(?<v>01(?:[ \-.]?[0-9]){8})" + UkPatterns.After),
    ];

    private static Regex InternationalOf(int digits) => UkPatterns.Make(
        @"(?<![\p{L}\p{N}+])(?<v>(?:\+|00)[ ]?44(?:[ \-.]?\(0\))?(?:[ \-.]?[0-9]){" + digits.ToString(CultureInfo.InvariantCulture) + "})" + UkPatterns.After);

    // Longer than the longest written number with its separators ("0044 (0)20 7946 0123" and the like).
    private const int NumberWindow = 40;

    private const string Day = "(?:0?[1-9]|[12][0-9]|3[01])";

    private const string Month = "(?:0?[1-9]|1[0-2])";

    // Day-month-year, month-day-year and year-month-day with a four-digit year and one separator used twice.
    private static readonly Regex FullDate = UkPatterns.Make(
        @"(?<![0-9])(?:(?:" + Day + @"(?<s>[\-./ ])" + Month + "|" + Month + @"(?<s>[\-./ ])" + Day + @")\k<s>(?:19|20)[0-9]{2}" +
        @"|(?:19|20)[0-9]{2}(?<u>[\-./ ])" + Month + @"\k<u>" + Day + ")(?![0-9])");

    // A two-digit-year date is never written with blanks.
    private static readonly Regex ShortDate = UkPatterns.Make(
        "(?<![0-9])(?:" + Day + @"(?<t>[\-./])" + Month + "|" + Month + @"(?<t>[\-./])" + Day + @")\k<t>[0-9]{2}(?![0-9])");

    // A clock time with a colon, and a free-standing clock time with a dot.
    private static readonly Regex ClockTime = UkPatterns.Make(
        @"(?<![0-9])(?:[0-9]{1,2}(?::[0-9]{2}){1,2}|(?<![^\s(\[])(?:[01]?[0-9]|2[0-3])\.[0-5][0-9](?!\.[0-9]))(?![0-9])");

    private enum WrittenKind { Time, ShortDate, FullDate }

    /// <summary>The written dates and times of one text, indexed by position so that judging a candidate costs only its own length.</summary>
    private sealed class Written
    {
        private readonly string _text;

        private readonly List<(int Start, int End, WrittenKind Kind)> _tokens = [];

        private readonly int[] _owner;   // 0 = none, otherwise 1 + index into _tokens

        public Written(string text)
        {
            _text = text;
            _owner = new int[text.Length];
            Add(ClockTime.Matches(text), WrittenKind.Time);
            Add(ShortDate.Matches(text), WrittenKind.ShortDate);
            Add(FullDate.Matches(text), WrittenKind.FullDate);    // added last: a full date wins the positions it shares
        }

        private void Add(MatchCollection matches, WrittenKind kind)
        {
            foreach (Match m in matches)
            {
                _tokens.Add((m.Index, m.Index + m.Length, kind));
                Array.Fill(_owner, _tokens.Count, m.Index, m.Length);
            }
        }

        /// <summary>True when the candidate is a number in its own right (the three rules in the class remarks).</summary>
        private bool Allows(Group candidate)
        {
            int start = candidate.Index;
            int end = start + candidate.Length;
            // "+44" and "0044" are a phone context of their own (no national number starts with two zeros).
            bool? labelled = _text[start] == '+' || (_text[start] == '0' && _text[start + 1] == '0') ? true : null;
            bool startsWithTime = false;
            int others = 0;
            int last = 0;
            for (int i = start; i < end; i++)
            {
                if (_owner[i] == 0 || _owner[i] == last) continue;
                last = _owner[i];
                var (tokenStart, tokenEnd, kind) = _tokens[last - 1];
                if (tokenStart < start) return false;
                if (tokenEnd > end)
                {
                    bool yearAfterTheNumber = kind == WrittenKind.FullDate && tokenStart > start && end - tokenStart == 5 && tokenEnd - end == 5 &&
                        (_text[tokenStart + 2] == ' ' || (labelled ??= Labelled(start)));
                    if (!yearAfterTheNumber) return false;
                    continue;
                }

                if (tokenStart == start)
                {
                    if (kind != WrittenKind.Time || NumberStandsAfter(tokenEnd, end)) return false;
                    startsWithTime = true;
                    continue;
                }

                others++;
                if (kind != WrittenKind.Time && !HasAn02xPrefix(start) && !(labelled ??= Labelled(start))) return false;
            }

            return !startsWithTime || others == 0 || (labelled ??= Labelled(start));
        }

        private bool Labelled(int start) => LabelEndsHere.Match(_text, start) is { Success: true } m && m.Index == start;

        // Looked for in a window that is longer than any number, never to the end of the text: the cost stays proportional to the candidate. The window starts at the
        // end of a time, which is never followed by a digit, so no number can begin at its very first character and lose what stands before it.
        private bool NumberStandsAfter(int position, int end)
        {
            string window = _text.Substring(position, Math.Min(_text.Length - position, end - position + NumberWindow));
            return National.Concat(International).Any(pattern => pattern.Match(window) is { Success: true } m && position + m.Groups["v"].Index < end);
        }

        // "02x" written as its own group: the only UK numbers with a three-digit first group.
        private bool HasAn02xPrefix(int start) =>
            _text[start] == '0' && _text[start + 1] == '2' && char.IsAsciiDigit(_text[start + 2]) && !char.IsAsciiDigit(_text[start + 3]);

        /// <summary>Every match of <paramref name="pattern"/> that is allowed. After a refused candidate the search resumes one character later, not after it.</summary>
        public IEnumerable<Group> Numbers(Regex pattern)
        {
            var m = pattern.Match(_text);
            while (m.Success)
            {
                var v = m.Groups["v"];
                if (Allows(v))
                {
                    yield return v;
                    m = m.NextMatch();
                }
                else
                {
                    m = pattern.Match(_text, v.Index + 1);
                }
            }
        }
    }

    private const string Label = @"(?:tel(?:ephone)?|phone|mobile|mob|cell|call|fax|contact(?:[ ]number)?)\.?";

    private static readonly Regex LabelledContiguous = UkPatterns.Make(
        UkPatterns.Before + Label + UkPatterns.GapOpt + @"(?<![0-9])(?<v>0[1-37][0-9]{9}|01[0-9]{8})" + UkPatterns.After, ignoreCase: true);

    // Matches (empty) exactly where a phone label and its gap end: asked at the first character of a candidate.
    private static readonly Regex LabelEndsHere = UkPatterns.Make(@"\G(?<=" + UkPatterns.Before + Label + UkPatterns.GapOpt + ")", ignoreCase: true);

    // Something that goes on from a digit into other information: after blanks, a letter or a unit sign ("2 people", "1 pm", "5 %"); or joined straight on, a unit
    // sign, or one punctuation mark and more text ("1/12", "1,000", "1.5", "1-Dec"). A line break, a tab, a bracket or a sentence mark followed by a blank is not.
    private static readonly Regex GoesOn = UkPatterns.Make(@"\G(?:[  ]+[\p{L}\p{S}%‰]|[\p{S}%‰]|[,.:/'’\-][\p{L}\p{N}])");

    /// <summary>
    /// THE BOUNDARY between a number and what is written after it. Only a ten-digit 01 number (nine after "+44") can be read two ways, with or without one more digit.
    /// That digit belongs to what follows, not to the number, when all of this holds: it stands alone behind a blank; something goes on from it
    /// (<see cref="GoesOn"/>); and the number is complete without it. Otherwise it stays covered -- a digit joined to the number, or followed by nothing, cannot be told
    /// apart from the number. A conventionally written number never ends in a lone digit, so its last digit is never given away.
    /// </summary>
    private static int LengthOfTheNumber(string text, Group candidate)
    {
        int cut = candidate.Length - 2;
        if (cut < 1 || candidate.Value[cut] != ' ' || !GoesOn.IsMatch(text, candidate.Index + candidate.Length)) return candidate.Length;
        return NumberOf(candidate.Value[..cut]) is null ? candidate.Length : cut;
    }

    /// <summary>The national significant number of a written number (national, or "+44"/"0044" form), or null when it is not a personal UK number shape.</summary>
    private static string? NumberOf(string written)
    {
        string digits = UkPatterns.Digits(written);
        bool international = written[0] == '+' || digits.StartsWith("00", StringComparison.Ordinal);
        if (!international) return digits.Length > 1 ? Nsn(digits[1..]) : null;
        if (written.Contains("(0)", StringComparison.Ordinal)) digits = digits.Remove(digits.IndexOf('0', written[0] == '+' ? 2 : 4), 1);   // the national-prefix zero shown in brackets
        digits = digits.StartsWith("0044", StringComparison.Ordinal) ? digits[4..] : digits.StartsWith("44", StringComparison.Ordinal) ? digits[2..] : digits;
        return Nsn(digits);
    }

    /// <summary>Returns the national significant number (without the leading 0) when <paramref name="digits"/> (all digits, with country code or leading 0 removed) is a personal UK number shape, else null.</summary>
    private static string? Nsn(string nsn)
    {
        if (nsn.Length is < 9 or > 10) return null;
        char first = nsn[0];
        if (first == '7') return nsn.Length == 10 && nsn[1] is not ('0' or '6') ? nsn : null;
        if (first == '1') return nsn.Length is 9 or 10 ? nsn : null;
        if (first is '2' or '3') return nsn.Length == 10 ? nsn : null;
        return null;
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();

        var written = new Written(text);
        foreach (var v in International.SelectMany(written.Numbers))
        {
            int length = LengthOfTheNumber(text, v);
            if (NumberOf(v.Value[..length]) is { } nsn) hits.Add(new UkHit(v.Index, length, "+44" + nsn, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S));
        }

        foreach (Match m in LabelledContiguous.Matches(text))
        {
            var v = m.Groups["v"];
            if (Nsn(v.Value[1..]) is { } nsn) hits.Add(new UkHit(v.Index, v.Length, "+44" + nsn, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        foreach (var v in National.SelectMany(written.Numbers))
        {
            string digits = UkPatterns.Digits(v.Value);
            bool separated = digits.Length != v.Length;
            bool mobile = digits.Length >= 2 && digits[1] == '7';
            if (!mobile && !separated) continue;                         // a contiguous landline-shaped run needs a label (above)
            if (digits.Length != 11 && !(digits.Length == 10 && digits[1] == '1' && separated)) continue;
            int length = LengthOfTheNumber(text, v);
            if (NumberOf(v.Value[..length]) is { } nsn) hits.Add(new UkHit(v.Index, length, "+44" + nsn, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.S));
        }

        return UkHits.Merge(hits);
    }
}

/// <summary>
/// Address: a house number (optionally preceded by Flat/Apartment N), one to four capitalised words ending in a street designator (Road, Street, Avenue, ...), up to four
/// locality words, and a UK postcode, all on one line. A postcode alone identifies an area, not a dwelling, and is not read. Royal Mail PAF is not embedded: the street
/// designators are a fixed list, so an address without one (a named house, a farm) is not read (documented limit).
/// </summary>
public static class UkAddress
{
    private static readonly Regex Postcode = UkPatterns.Make(
        UkPatterns.Before + "(?<pc>(?:GIR[ ]?0AA|[A-Z]{1,2}[0-9][A-Z0-9]?[ ]?[0-9][ABD-HJLNP-UW-Z]{2}))" + UkPatterns.After);

    private static readonly Regex Full = UkPatterns.Make(
        @"\A(?:(?:Flat|Apartment|Apt|Unit)[ ]?[0-9A-Z]{1,4}[ ,]+)?[0-9]{1,4}[A-Za-z]?(?:[-\u2013][0-9]{1,4}[A-Za-z]?)?[ ,]+" +
        @"(?:[A-Z][A-Za-z'\u2019.\-]{0,24}[ ]){0,3}" +
        @"(?:Road|Rd|Street|St|Avenue|Ave|Lane|Close|Drive|Way|Court|Crescent|Gardens|Place|Terrace|Grove|Square|Hill|Park|Row|Walk|Mews|Rise|Green|Gate|Parade|Mount|Villas|View)" +
        @"(?:[ ,]+[A-Z][A-Za-z'\u2019.\-]{1,24}){0,4}[ ,]*\z");

    private const int Window = 110;

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Postcode.Matches(text))
        {
            var pc = m.Groups["pc"];
            int lineStart = text.LastIndexOf('\n', Math.Max(pc.Index - 1, 0)) + 1;
            int from = Math.Max(lineStart, pc.Index - Window);
            int start = -1;
            for (int i = from; i < pc.Index; i++)
            {
                char c = text[i];
                bool startsNumber = c >= '0' && c <= '9' && (i == from || !char.IsLetterOrDigit(text[i - 1]));
                bool startsFlat = (c is 'F' or 'A' or 'U') && (i == from || !char.IsLetterOrDigit(text[i - 1]));
                if (!startsNumber && !startsFlat) continue;
                if (Full.IsMatch(text.Substring(i, pc.Index - i))) { start = i; break; }
            }

            if (start < 0) continue;
            string canonical = Regex.Replace(text.Substring(start, pc.Index + pc.Length - start), @"[ \t,]+", " ").ToUpperInvariant();
            hits.Add(new UkHit(start, pc.Index + pc.Length - start, canonical, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.S));
        }

        return UkHits.Merge(hits);
    }
}

/// <summary>
/// Name: a label (full name, surname, forename, first/last/family/given name, patient/customer name, account holder; a bare "name" is a weaker generic label) followed by an
/// explicit separator and one to four capitalised words, or an honorific (Mr, Mrs, Ms, Miss, Mx, Dr, Prof, Sir, Dame, Lord, Lady, Rev) followed by capitalised words. A name
/// ends before the label of the next field on the line. Names without a label or an honorific are not read.
/// </summary>
public static class UkName
{
    private const string Token = @"\p{Lu}[\p{L}'\u2019\-]{1,24}";

    private const string Tokens = Token + "(?:[ ](?:" + GlobalNameParticles.Alternation + "[ ])?" + Token + "){0,3}";

    private static readonly Regex Specific = UkPatterns.Make(
        UkPatterns.Before + @"(?i:full[ ]name|first[ ]name|last[ ]name|given[ ]name|family[ ]name|middle[ ]name|forename|surname|patient(?:[ ]name)?|customer[ ]name|account[ ]holder(?:[ ]name)?)" +
        UkPatterns.GapReq + "(?<v>" + Tokens + ")");

    // COMMON-WP01 D1: a SURNAME that begins with a lower-case particle ("Surname: van der Berg"): the label names a surname, the first word is a particle and a capitalised word follows.
    private static readonly Regex SurnameLed = UkPatterns.Make(
        UkPatterns.Before + @"(?i:last[ ]name|family[ ]name|surname)" + UkPatterns.GapReq + "(?<v>(?:" + GlobalNameParticles.Alternation + "[ ])+" + Tokens + ")");

    private static readonly Regex Generic = UkPatterns.Make(
        UkPatterns.Before + @"(?i:name)" + UkPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Honorific = UkPatterns.Make(
        @"(?<![\p{L}\p{N}.])(?:Mr|Mrs|Ms|Miss|Mx|Dr|Prof|Sir|Dame|Lord|Lady|Rev)\.?[ ](?<v>" + Tokens + ")");

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "Address", "Phone", "Tel", "Telephone", "Mobile", "Email", "Date", "DOB", "NHS", "National", "Insurance", "Passport", "Account", "Sort", "Postcode",
        "Post", "UTR", "Licence", "License", "Driving", "Number", "Name", "Surname", "Forename", "Contact", "Reference", "Ref", "Tax",
    };

    private static UkHit? Build(Group v, string text, RiskLevel level, DetectionConfidence confidence, bool led = false)
    {
        // Keep the leading tokens up to the first word that names another field.
        string value = v.Value;
        int end = 0;
        int pos = 0;
        int tokens = 0;
        while (pos < value.Length)
        {
            int next = value.IndexOf(' ', pos);
            string token = next < 0 ? value[pos..] : value[pos..next];
            if (Stop.Contains(token) || GlobalNameParticles.StartsNextField(token, tokens > 0, text, v.Index + (next < 0 ? value.Length : next))) break;
            end = next < 0 ? value.Length : next;
            tokens++;
            if (next < 0) break;
            pos = next + 1;
        }

        end = GlobalNameParticles.TrimTrailing(value, end, out int dropped);
        tokens -= dropped;
        if (led && GlobalNameParticles.AllParticles(value[..end])) return null;
        if (tokens == 0 || end == 0) return null;
        string kept = value[..end];
        return new UkHit(v.Index, kept.Length, kept, level, confidence, ResolutionEvidence.SC);
    }

    internal static IReadOnlyList<UkHit> Scan(string text)
    {
        var hits = new List<UkHit>();
        foreach (Match m in Specific.Matches(text))
        {
            if (Build(m.Groups["v"], text, RiskLevel.Level2, DetectionConfidence.Medium) is { } h) hits.Add(h);
        }

        foreach (Match m in SurnameLed.Matches(text))
        {
            if (Build(m.Groups["v"], text, RiskLevel.Level2, DetectionConfidence.Medium, led: true) is { } h) hits.Add(h);
        }

        foreach (Match m in Generic.Matches(text))
        {
            if (Build(m.Groups["v"], text, RiskLevel.Level1, DetectionConfidence.Medium) is { } h) hits.Add(h);       // Level 1 + Medium = the user is asked (Low would be a Bypass)
        }

        foreach (Match m in Honorific.Matches(text))
        {
            if (Build(m.Groups["v"], text, RiskLevel.Level1, DetectionConfidence.Medium) is { } h) hits.Add(h);
        }

        return UkHits.Merge(hits);
    }
}
