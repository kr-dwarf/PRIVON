using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.InProductIntegration;

// PRIVON 0.4.4 (IN-WP01) -- the India detection cores. Pure functions over the RAW text that return spans in raw UTF-16 coordinates (this pack folds nothing). Nothing here
// reads settings, storage, the clock or the network, and no third-party data set is embedded.
//
// DESIGN RULES (docs/in-pack.md; enforced by tests):
//   * A digit run is never an Indian identifier because of its length. Without a label only shapes that carry their own evidence are read: a PAN, a GSTIN, a "+91" number,
//     "NNNNN NNNNN" with a mobile first digit, a house token + parts + PIN address, and (as a question) twelve digits in groups of four that pass the Aadhaar check.
//   * Latin script and ASCII digits only. Text in other scripts is never an error: it simply is not read.
//   * A check rule whose source is not official (the Aadhaar Verhoeff check) never hides a value: it only lets an unlabelled value be ASKED about, and a label is enough
//     without it. No check rule is applied to a PAN, GSTIN, EPIC, passport or account number.
//   * Every pattern is bounded and the matching is linear. An exception (a match timeout) is never caught: a scan that failed must not look like "nothing found".
//
// OFFICIAL BASIS AND ITS LIMITS: docs/in-pack.md.
internal static class InPatterns
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>One blank inside a number: a space, a no-break space or a narrow no-break space.</summary>
    public const string Blank = @"[   ]";

    /// <summary>One hyphen-like character: ASCII hyphen, U+2010..2015, minus sign U+2212.</summary>
    public const string Hy = @"[\-‐-―−]";

    /// <summary>A group separator inside a number: a blank or a hyphen.</summary>
    public const string Sep = "(?:" + Hy + "|" + Blank + ")";

    /// <summary>One or two separators between the groups of a LABELLED number (a double space is a typing habit, not a different number).</summary>
    public const string SepLoose = "(?:" + Hy + "|" + Blank + "){1,2}";

    /// <summary>A value starts here: nothing alphanumeric before it (an underscore does not block: file names carry identifiers), and it is not joined to earlier digits by a dot or a hyphen.</summary>
    public const string Start = @"(?<![\p{L}\p{N}])(?<!\p{N}[.\-])";

    /// <summary>A value ends here: nothing alphanumeric after it (an underscore does not block), and no further digits joined by a dot or a hyphen.</summary>
    public const string End = @"(?![\p{L}\p{N}])(?![.\-]\p{N})";

    private const string Line = @"(?:\r?\n[ \t|]{0,6})?";

    private const string Separator = @"(?:[:=#|,]|" + Hy + @"|is(?=[ \t ]))";

    /// <summary>"No.", "no", "num", "number" or "#" written between a label and its value.</summary>
    private const string NumberWord = @"(?:[  ]{0,3}(?:no\.?|num\.?|number|#))?";

    private const string NumberWordRequired = @"[  ]{0,3}(?:no\.?|num\.?|number|#)";

    /// <summary>After an identifier label that needs no separator: a number word, blanks, at most one separator, at most ONE line break. All bounded.</summary>
    public const string GapOpt = NumberWord + @"(?:[ \t ]{0,6}" + Separator + @")?[ \t ]{0,6}" + Line;

    /// <summary>After a SHORT or common-word label: a real separator, a number word, a tab or a line break is required; a blank alone is not enough.</summary>
    public const string GapReq =
        @"(?:" + NumberWordRequired + @"[ \t ]{0,6}(?:" + Separator + @")?[ \t ]{0,6}" + Line +
        @"|[ \t ]{0,6}" + Separator + @"[ \t ]{0,6}" + Line + @"|[ ]{0,6}\t[ \t]{0,6}" + Line + @"|[ \t]{0,6}\r?\n[ \t|]{0,6})";

    // Not RegexOptions.Compiled (0.4.7): compiling every expression of a pack to IL at its first use cost seconds of CPU at the first protection after a country is switched on; the interpreter builds at once and is fast enough for clipboard-sized text.
    public static Regex Make(string pattern, bool ignoreCase = false) =>
        new(pattern, RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None), Timeout);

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

    /// <summary>Upper-case ASCII letters and digits only.</summary>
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
                sb.Append('�');
            }
            else
            {
                sb?.Append(c);
            }
        }

        return sb?.ToString() ?? value;
    }

    public static bool AllDigits(string? s, int length)
    {
        if (s is null || s.Length != length) return false;
        foreach (char c in s)
        {
            if (c < '0' || c > '9') return false;
        }

        return true;
    }
}

internal readonly record struct InHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence)
{
    /// <summary>Position, length and classification only: the canonical value is personal data and is never printed.</summary>
    public override string ToString() => $"InHit {{ Start = {Start}, Length = {Length}, Level = {Level} }}";
}

internal static class InHits
{
    /// <summary>Drops a later hit that overlaps an earlier one (hits are produced strongest-first), then returns the rest in position order. Linear in the covered length.</summary>
    public static IReadOnlyList<InHit> Merge(List<InHit> strongestFirst)
    {
        var kept = new List<InHit>(strongestFirst.Count);
        int last = 0;
        foreach (var hit in strongestFirst) last = Math.Max(last, hit.Start + hit.Length);
        var taken = new System.Collections.BitArray(last);
        foreach (var hit in strongestFirst)
        {
            bool overlaps = false;
            for (int i = hit.Start; i < hit.Start + hit.Length && !overlaps; i++) overlaps = taken[i];
            if (overlaps) continue;
            for (int i = hit.Start; i < hit.Start + hit.Length; i++) taken[i] = true;
            kept.Add(hit);
        }

        kept.Sort((a, b) => a.Start.CompareTo(b.Start));
        return kept;
    }

    /// <summary>Adds one hit for every match of <paramref name="pattern"/> whose "v" group <paramref name="canonical"/> accepts (returns non-null).</summary>
    public static void Add(
        List<InHit> hits, Regex pattern, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            if (v.Success && canonical(v.Value) is { } c) hits.Add(new InHit(v.Index, v.Length, c, level, confidence, evidence));
        }
    }

    /// <summary>
    /// A value this text has already identified is the same value wherever else it stands (grouped or together, also in a file name), so it takes the same level and the same
    /// canonical value: it is neither asked about twice nor left in clear. <paramref name="finder"/> must expose the written value as group "v"; <paramref name="canonical"/>
    /// reduces what it finds to the canonical form (null: not this kind of value).
    /// </summary>
    public static void Repeat(List<InHit> hits, string text, Regex finder, Func<string, string?> canonical, Func<InHit, bool> identifying)
    {
        Dictionary<string, InHit>? known = null;
        foreach (var hit in hits)
        {
            if (identifying(hit)) (known ??= new Dictionary<string, InHit>(StringComparer.Ordinal)).TryAdd(hit.Canonical, hit);
        }

        if (known is null) return;
        foreach (Match m in finder.Matches(text))
        {
            var v = m.Groups["v"];
            if (canonical(v.Value) is { } key && known.TryGetValue(key, out var source)) hits.Add(source with { Start = v.Index, Length = v.Length });
        }
    }
}

/// <summary>
/// Aadhaar number: twelve digits (the Aadhaar Act; random, no relation to the holder). Behind a label (Aadhaar, Aadhar, UID, UIDAI) twelve digits written together or in groups
/// of four are Level 3 without any check. Twelve digits in groups of four with no label are read only when the first digit is 2-9 and the Verhoeff check digit is right (both
/// second-hand rules, see docs/in-pack.md) and only as a question (Level 1): about one in ten random groups passes. Twelve digits written together with no label are not read.
/// A Masked Aadhaar (first eight digits hidden, UIDAI) is never read.
/// </summary>
public static class InAadhaar
{
    private const string Grouped = "[0-9]{4}" + InPatterns.SepLoose + "[0-9]{4}" + InPatterns.SepLoose + "[0-9]{4}";

    // "Aadhaar (UID):" -- a short parenthesised qualifier may follow the label.
    private const string Label = @"(?:aadhaar|aadhar|adhaar|uidai|uid)(?:[ ]card)?(?:[ ]?\([^()\r\n]{1,16}\))?";

    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Label + InPatterns.GapOpt + InPatterns.Start + "(?<v>" + Grouped + "|[0-9]{12})" + InPatterns.End, ignoreCase: true);

    // Twelve digits in groups of four with one separator style, first digit 2-9. Not part of a longer grouped run (a 16-digit card number), a path, an address, a currency amount.
    private static readonly Regex Unlabelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_@+#/\\\p{Sc}])(?<!\p{N}[.\-])(?<![0-9]{4}" + InPatterns.Sep + ")" +
        @"(?<v>[2-9][0-9]{3}(?<s>" + InPatterns.Sep + ")[0-9]{4}\\k<s>[0-9]{4})" +
        @"(?![\p{L}\p{N}])(?![.\-]\p{N})(?!" + InPatterns.Sep + "[0-9]{4}(?![0-9]))");

    private static readonly Regex AnyTwelve = InPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + InPatterns.Sep + @")(?=(?<v>[0-9]{4}" + InPatterns.Sep + "?[0-9]{4}" + InPatterns.Sep + "?[0-9]{4})(?![0-9]))");

    // The Verhoeff multiplication table d and permutation table p (the published algorithm).
    private static readonly int[,] D =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 2, 3, 4, 0, 6, 7, 8, 9, 5 }, { 2, 3, 4, 0, 1, 7, 8, 9, 5, 6 }, { 3, 4, 0, 1, 2, 8, 9, 5, 6, 7 }, { 4, 0, 1, 2, 3, 9, 5, 6, 7, 8 },
        { 5, 9, 8, 7, 6, 0, 4, 3, 2, 1 }, { 6, 5, 9, 8, 7, 1, 0, 4, 3, 2 }, { 7, 6, 5, 9, 8, 2, 1, 0, 4, 3 }, { 8, 7, 6, 5, 9, 3, 2, 1, 0, 4 }, { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 },
    };

    private static readonly int[,] P =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 5, 7, 6, 2, 8, 3, 0, 9, 4 }, { 5, 8, 0, 3, 7, 9, 6, 1, 4, 2 }, { 8, 9, 1, 6, 0, 4, 3, 5, 2, 7 },
        { 9, 4, 5, 3, 1, 2, 6, 8, 7, 0 }, { 4, 2, 8, 6, 5, 7, 3, 9, 0, 1 }, { 2, 7, 9, 3, 8, 0, 6, 4, 1, 5 }, { 7, 0, 4, 6, 9, 1, 3, 2, 5, 8 },
    };

    /// <summary>Twelve digits, the first 2-9, and a valid Verhoeff check digit (second-hand rules: no UIDAI page that could be read states them).</summary>
    public static bool IsValid(string? twelveDigits)
    {
        if (!InPatterns.AllDigits(twelveDigits, 12) || twelveDigits![0] < '2') return false;
        int c = 0;
        for (int i = 0; i < 12; i++) c = D[c, P[i % 8, twelveDigits[11 - i] - '0']];
        return c == 0;
    }

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, InPatterns.Digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        InHits.Repeat(hits, text, AnyTwelve, v => InPatterns.Digits(v) is { Length: 12 } d ? d : null, h => h.Level == RiskLevel.Level3);
        InHits.Add(hits, Unlabelled, text, v => InPatterns.Digits(v) is { } d && IsValid(d) ? d : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);
        return InHits.Merge(hits);
    }
}

/// <summary>Virtual ID: an interchangeable 16-digit random number mapped to an Aadhaar number (UIDAI Office Memorandum of 11.08.2022). Read only behind a label: sixteen digits are also a card number.</summary>
public static class InVid
{
    private const string Grouped = "[0-9]{4}" + InPatterns.SepLoose + "[0-9]{4}" + InPatterns.SepLoose + "[0-9]{4}" + InPatterns.SepLoose + "[0-9]{4}";

    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:vid|virtual[ ](?:id|identity|identifier))" + InPatterns.GapOpt + InPatterns.Start + "(?<v>" + Grouped + "|[0-9]{16})" + InPatterns.End, ignoreCase: true);

    private static readonly Regex AnySixteen = InPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + InPatterns.Sep + @")(?=(?<v>[0-9]{4}" + InPatterns.Sep + "?[0-9]{4}" + InPatterns.Sep + "?[0-9]{4}" + InPatterns.Sep + "?[0-9]{4})(?![0-9]))");

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, InPatterns.Digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        InHits.Repeat(hits, text, AnySixteen, v => InPatterns.Digits(v) is { Length: 16 } d ? d : null, _ => true);
        return InHits.Merge(hits);
    }
}

/// <summary>
/// Permanent Account Number (Income Tax Department): ten characters, three letters, a fourth letter for the holder type (A association of persons, B body of individuals,
/// C company, F firm, G government, H Hindu undivided family, J artificial juridical person, L local authority, P individual, T trust), a fifth letter, four digits and a
/// letter (an unpublished check letter, not applied). An individual's PAN (P) is Level 3, the other holder types Level 2. Upper case without a label; a label allows lower case.
/// </summary>
public static class InPan
{
    internal const string Shape = "[A-Z]{3}[ABCFGHJLPT][A-Z][0-9]{4}[A-Z]";

    private static readonly Regex Bare = InPatterns.Make(InPatterns.Start + "(?<v>" + Shape + ")" + InPatterns.End);

    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:PAN(?:[ ]card)?|permanent[ ]account[ ]number)" + InPatterns.GapOpt + InPatterns.Start + "(?<v>" + Shape + ")" + InPatterns.End, ignoreCase: true);

    private static readonly Regex AnyPan = InPatterns.Make(@"(?<![\p{L}\p{N}])(?<v>[A-Za-z]{5}[0-9]{4}[A-Za-z])(?![\p{L}\p{N}])");

    private static RiskLevel LevelOf(string canonical) => canonical[3] == 'P' ? RiskLevel.Level3 : RiskLevel.Level2;

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            string canonical = InPatterns.Compact(v.Value);
            hits.Add(new InHit(v.Index, v.Length, canonical, LevelOf(canonical), DetectionConfidence.High, ResolutionEvidence.SC));
        }

        foreach (Match m in Bare.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new InHit(v.Index, v.Length, v.Value, LevelOf(v.Value), v.Value[3] == 'P' ? DetectionConfidence.High : DetectionConfidence.Medium, ResolutionEvidence.S));
        }

        // A PAN identified above (with a label, or in upper case) is that PAN wherever it stands again, also in lower case.
        InHits.Repeat(hits, text, AnyPan, v => InPatterns.Compact(v), _ => true);
        return InHits.Merge(hits);
    }
}

/// <summary>Tax Deduction and Collection Account Number (Income Tax Department): four letters, five digits, a letter. It belongs to a deductor, so it is read only behind a label, at Level 2.</summary>
public static class InTan
{
    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:TAN|T\.A\.N\.?|tax[ ]deduction(?:[ ]and[ ]collection)?[ ]account[ ]number)" + InPatterns.GapOpt +
        InPatterns.Start + "(?<v>[A-Z]{4}[0-9]{5}[A-Z])" + InPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, InPatterns.Compact, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }
}

/// <summary>
/// GSTIN (CGST Rules 2017, rule 10): two characters for the State code, ten for the PAN or the TAN, two for the entity code and one checksum character. The state code is not
/// checked against a list, the entity code is any two letters or digits and no checksum is applied (none is published). The fifteen characters are ONE value, so the PAN
/// inside it is replaced with it: Level 3 when that PAN is an individual's, Level 2 otherwise.
/// </summary>
public static class InGstin
{
    private const string Core = "(?:" + InPan.Shape + "|[A-Z]{4}[0-9]{5}[A-Z])";

    private const string Value = "(?!00)[0-9]{2}" + Core + "[0-9A-Z]{3}";

    private static readonly Regex Bare = InPatterns.Make(InPatterns.Start + "(?<v>" + Value + ")" + InPatterns.End);

    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:GSTIN|GST[ ]?(?:no|number|identification[ ]number)|goods[ ]and[ ]services[ ]tax[ ]identification[ ]number)" + InPatterns.GapOpt +
        InPatterns.Start + "(?<v>" + Value + ")" + InPatterns.End, ignoreCase: true);

    // A PAN core has a letter at index 6 (its fifth letter) and its holder-type letter at index 5; a TAN core has four letters and then digits.
    private static RiskLevel LevelOf(string canonical) => canonical[5] == 'P' && char.IsAsciiLetter(canonical[6]) ? RiskLevel.Level3 : RiskLevel.Level2;

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            string canonical = InPatterns.Compact(v.Value);
            hits.Add(new InHit(v.Index, v.Length, canonical, LevelOf(canonical), DetectionConfidence.High, ResolutionEvidence.SC));
        }

        foreach (Match m in Bare.Matches(text))
        {
            var v = m.Groups["v"];
            hits.Add(new InHit(v.Index, v.Length, v.Value, LevelOf(v.Value), DetectionConfidence.High, ResolutionEvidence.S));
        }

        return InHits.Merge(hits);
    }
}

/// <summary>Elector's Photo Identity Card number (Election Commission of India): three letters and seven digits. Read only behind a label.</summary>
public static class InEpic
{
    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:EPIC|e-?EPIC|voter[ ](?:id|card|id[ ]card)|elector(?:'s|’s)?[ ]photo[ ]identity[ ]card)" + InPatterns.GapOpt +
        InPatterns.Start + "(?<v>[A-Z]{3}[0-9]{7})" + InPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, InPatterns.Compact, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }
}

/// <summary>Passport number: one letter and seven digits, read only behind a label. The shape is not confirmed by an official text that could be read (docs/in-pack.md).</summary>
public static class InPassport
{
    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])passport" + InPatterns.GapOpt + InPatterns.Start + "(?<v>[A-Z][0-9]{7})" + InPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, InPatterns.Compact, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }
}

/// <summary>Driving licence number: state letters, RTO digits, a year and a seven-digit serial, read only behind a label. The shape is not confirmed by an official text that could be read.</summary>
public static class InDrivingLicence
{
    private const string Value = "[A-Z]{2}" + InPatterns.Sep + "?[0-9]{2}" + InPatterns.Sep + "?(?:19|20)[0-9]{2}" + InPatterns.Sep + "?[0-9]{7}";

    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:(?:driving|driver(?:'s|’s|s)?)[ ]licen[cs]e(?:[ ](?:card|no|number))?" + InPatterns.GapOpt + "|DL" + InPatterns.GapReq + ")" +
        InPatterns.Start + "(?<v>" + Value + ")" + InPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, InPatterns.Compact, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }
}

/// <summary>UPI address (VPA): name@handle. No official handle list could be read and none is embedded, so it is read only behind a label. The handle has no dot: an address with a dotted domain is an e-mail address.</summary>
public static class InUpi
{
    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:upi(?:[ ](?:id|address))?|vpa|virtual[ ]payment[ ]address|bhim)" + InPatterns.GapOpt +
        InPatterns.Start + @"(?<v>[A-Za-z0-9][A-Za-z0-9._\-]{1,63}@[A-Za-z][A-Za-z0-9]{2,31})" + @"(?![\p{L}\p{N}@])(?![.\-][\p{L}\p{N}])(?!\s*\(\s*dot\s*\))", ignoreCase: true);

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Labelled, text, v => v.ToLowerInvariant(), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }
}

/// <summary>
/// Bank account number: nine to eighteen digits (together, or in groups of four) behind an account label. No official length rule could be read; the range is the label-bound
/// reading only. The IFSC (RBI: four letters, a zero, six characters) is a public branch code and is NOT read.
/// </summary>
public static class InBankAccount
{
    private const string Value = "(?:[0-9]{9,18}|[0-9]{4}(?:" + InPatterns.Sep + "[0-9]{4}){2,3})";

    private static readonly Regex Strong = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:a/c|acct|(?:savings|current|salary|bank)[ ]account|account[ ](?:no|number|num)\b\.?)" + InPatterns.GapOpt +
        InPatterns.Start + "(?<v>" + Value + ")" + InPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex Bare = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])account" + InPatterns.GapReq + InPatterns.Start + "(?<v>" + Value + ")" + InPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Strong, text, v => Accepted(v), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        InHits.Add(hits, Bare, text, v => Accepted(v), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }

    private static string? Accepted(string written)
    {
        string digits = InPatterns.Digits(written);
        return digits.Length is >= 9 and <= 18 ? digits : null;
    }
}

/// <summary>
/// Indian telephone numbers: ten digits (TRAI: the mobile series is ten digits) after "+91" or "0091"; ten mobile-shaped digits (together or five and five, first digit 6-9)
/// behind a phone label, with an optional "0" or "91" before them; and "NNNNN NNNNN" with a first digit 6-9 with no label. A run of ten digits with no label and no "+91" is not read. The first-digit rule is common knowledge,
/// not an official text that could be read, so it only narrows the unlabelled grouped reading.
/// </summary>
public static class InPhone
{
    private const string Sep = InPatterns.Sep;

    // Ten digits in the usual groupings; the optional 0 is the trunk prefix of a number with an STD code.
    private static string Ten(string first) =>
        "(?:" + first + "[0-9]{9}" +
        "|" + first + "[0-9]{4}" + Sep + "[0-9]{5}" +
        @"|\(?0?" + first + "[0-9]\\)?" + Sep + "?[0-9]{4}" + Sep + "?[0-9]{4}" +
        @"|\(?0?" + first + "[0-9]{2}\\)?" + Sep + "?[0-9]{3}" + Sep + "?[0-9]{4}" +
        @"|\(?0?" + first + "[0-9]{3}\\)?" + Sep + "?[0-9]{3}" + Sep + "?[0-9]{3}" +
        @"|\(?0?" + first + "[0-9]\\)?" + Sep + "?[0-9]{8}" +
        @"|\(?0?" + first + "[0-9]{2}\\)?" + Sep + "?[0-9]{7}" +
        @"|\(?0?" + first + "[0-9]{3}\\)?" + Sep + "?[0-9]{6})";

    // Behind a label, without "+91", only the mobile shapes: ten digits together or five and five, first digit 6-9. A landline written with an STD code looks exactly like a
    // number of another country behind the same label (an Indian "020 2345 6789" and a UK "020 7946 0123"), so it needs "+91".
    private const string MobileOnly = "(?:[6-9][0-9]{9}|[6-9][0-9]{4}" + Sep + "[0-9]{5})";

    private const string International = @"(?:\+|00)" + InPatterns.Blank + "?91" + Sep + "?";

    private static readonly Regex Intl = InPatterns.Make(
        @"(?<![\p{L}\p{N}+])(?<v>" + International + Ten("[1-9]") + ")" + InPatterns.End);

    private const string Label =
        @"(?:mobile|mob|phone|ph|tel|telephone|cell|contact|whatsapp|call|fax)(?:[ ](?:no|number|num))?\.?";

    private static readonly Regex Labelled = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Label + InPatterns.GapOpt + @"(?<![\p{N}])(?<v>(?:" + International + "|91" + Sep + "?|0)?" + MobileOnly + ")" + InPatterns.End,
        ignoreCase: true);

    // Five and five with a mobile first digit. Not currency, not part of a longer grouped run or a longer number.
    private static readonly Regex Grouped = InPatterns.Make(
        @"(?<![\p{L}\p{N}_+\p{Sc}])(?<!\p{N}[.\-])(?<![0-9]" + Sep + @")(?<v>[6-9][0-9]{4}" + Sep + "[0-9]{5})" + InPatterns.End);

    internal static string Canonical(string written)
    {
        string digits = InPatterns.Digits(written);
        if (digits.StartsWith("0091", StringComparison.Ordinal)) digits = digits[4..];
        else if (written.StartsWith('+') && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
        else if (digits.Length == 12 && digits.StartsWith("91", StringComparison.Ordinal)) digits = digits[2..];
        if (digits.Length == 11 && digits[0] == '0') digits = digits[1..];      // the trunk 0 of an STD code, also after "+91"
        return "+91" + digits;
    }

    private static string? Ten10(string written) => Canonical(written) is { Length: 13 } c ? c : null;

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        InHits.Add(hits, Intl, text, Ten10, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S);
        InHits.Add(hits, Labelled, text, Ten10, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC);
        InHits.Add(hits, Grouped, text, Ten10, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.S);
        return InHits.Merge(hits);
    }
}

/// <summary>
/// Address on one line: a house token (Flat, House, Plot, Door, Shop, Room, Unit, "H.No." and a number), up to seven parts separated by commas or hyphens, and the six-digit PIN
/// (India Post: not starting with 0). The span runs from the house token to the end of the PIN; without a PIN there is no address. A PIN alone is read only behind the
/// words PIN / Pincode / PIN code / Postal code, as a question (Level 1): the word PIN is also a security code. No postal database is embedded.
/// </summary>
public static class InAddress
{
    private const string HouseValue = "(?:[A-Za-z]{0,2}-?[0-9]{1,5}(?:[/\\-][0-9A-Za-z]{1,5}){0,3}[A-Za-z]?)";

    private static readonly Regex House = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:(?i:flat|door|house|plot|villa|shop|room|unit)(?:[ ]{0,2}(?i:no\.?|number|#))?|(?i:h\.?[ ]?no\.?))[ ]{0,2}" + HouseValue + @"(?![\p{L}\p{N}])");

    private const string PinValue = "[1-9][0-9]{2}[ ]?[0-9]{3}";

    private static readonly Regex PinTail = InPatterns.Make(
        @"\G[ ]{0,2}[,\-–]?[ ]{0,2}(?:(?<l>(?i:pin[ ]?code|pincode|pin|postal[ ]code))[ ]{0,2}[:\-]?[ ]{0,2})?(?<p>" + PinValue + @")(?![\p{L}\p{N}])(?![.\-]\p{N})");

    // A part follows a comma or a hyphen (the next line too: addresses are often written one part per line). A full stop inside a part is accepted after an abbreviation of
    // one to three letters ("Opp. City Mall", "St. Mary's") and before a letter. A PIN follows a part WITHOUT a comma only when the part is a place name: one to three
    // capitalised words that are not a money or quantity word ("Pune 411001", "Uttar Pradesh 500034"; not "Total 125000" or "the meeting is at Noon 110001").
    private const string Money = "(?:rs|inr|total|price|rate|qty|amount|due|amt|cost|fee|fees|salary|balance|tax)";

    private static readonly Regex Part = InPatterns.Make(
        @"\G[ ]{0,2}[,\-–/][ ]{0,2}(?:\r?\n[ \t]{0,6})?(?:" +
        // first the place name that a PIN follows (so that a lazy generic part does not run on over the PIN), then any other part
        @"(?!(?i:" + Money + @")\b)(?<w2>\p{Lu}[\p{L}\p{M}'’]{0,30}(?:[ ]\p{Lu}[\p{L}\p{M}'’]{0,30}){0,2})(?=[ ]{1,2}" + PinValue + @"(?![\p{L}\p{N}]))" +
        @"|(?<w>[\p{L}\p{N}](?:[\p{L}\p{N}'’&()/ ]|(?<=(?<!\p{L})\p{L}{1,3})\.(?=[ ]?\p{L})){0,50}?)(?=[ ]{0,2}(?:[,\-–;]|\r|\n|$)))");

    private static readonly Regex LabelledPin = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:(?:pin[ ]?code|pincode|postal[ ]code)" + InPatterns.GapOpt + "|pin" + InPatterns.GapReq + ")" +
        InPatterns.Start + "(?<v>" + PinValue + ")" + InPatterns.End, ignoreCase: true);

    private const int MaxParts = 7;

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        foreach (Match m in House.Matches(text))
        {
            int at = m.Index + m.Length;
            int end = -1;
            for (int parts = 0; parts <= MaxParts; parts++)
            {
                var pin = PinTail.Match(text, at);
                if (pin.Success)
                {
                    // A house token followed straight by six digits ("Shop 4 - 125000") is an amount, not an address; with its own PIN label it is not.
                    if (parts == 0 && !pin.Groups["l"].Success) break;
                    end = pin.Index + pin.Length;
                    break;
                }

                var part = parts < MaxParts ? Part.Match(text, at) : Match.Empty;
                if (!part.Success) break;
                at = part.Index + part.Length;
            }

            if (end < 0) continue;
            hits.Add(new InHit(m.Index, end - m.Index, text.Substring(m.Index, end - m.Index).ToUpperInvariant(), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        InHits.Add(hits, LabelledPin, text, v => InPatterns.Digits(v), RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return InHits.Merge(hits);
    }
}

/// <summary>
/// Name next to a label with a real separator, or after an honorific or a relation word (S/o, D/o, W/o, C/o). Labels that name a person's name ("full name", "father's name",
/// "name of applicant" …) are Level 2; role words ("applicant", "customer", "account holder" …) need at least two words; a relation word is Level 2; a bare "name" and
/// honorifics are only a question (Level 1). A name ends before the label of the next field. Names without a label or an honorific, and names in other scripts, are not read.
/// </summary>
public static class InName
{
    // A name may be written with a no-break space or a slash between its words ("Ramesh/Suresh Kumar"); "S/o", "D/o", "W/o" and "C/o" end it (see Add).
    // A name token never ends inside an identifier that goes on with letters and a digit ("ABCPD1234E": a PAN that follows a name has its own reading and must not lose its front to the
    // name). A hyphen or a dot before a number ("Sharma-2") does not make an identifier.
    // The look-ahead is bounded (30 characters) so that a long run of capitals stays linear.
    // A full stop is part of a token inside it (R.K.) or after a one- or two-letter abbreviation (R., Jr., Dr.). After a longer word it ends the sentence, not the name.
    private const string Token = @"\p{Lu}(?:[\p{L}\p{M}'’\-]|\.(?=\p{L})){0,24}(?:(?<=(?<![\p{L}\p{M}])(?:(?:\p{L}\p{M}*){1,2}|(?i:Mohd|Moh|Smt|Geo|Chas|Thos|Jas|Robt|Benj|Jno|Ste|Mme|Mlle|Mrs|Prof)))\.)?(?![\p{L}\p{M}]{0,30}\p{N})";

    private const string Tokens = Token + "(?:[ \u00A0/](?:" + GlobalNameParticles.Alternation + "[ ])?" + Token + "){0,4}";

    private static readonly Regex Specific = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:full[ ]name|first[ ]name|last[ ]name|middle[ ]name|surname|(?:father|mother|spouse|husband|wife|guardian|parent|applicant|customer|candidate|patient|employee|beneficiary|nominee)(?:'s|’s|s)?[ ]name|name[ ]of[ ](?:the[ ])?(?:applicant|customer|account[ ]holder|patient|beneficiary|candidate|employee|father|mother|spouse|guardian|holder|nominee)|account[ ]holder(?:(?:'s|’s)?[ ]name)?)" +
        InPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Relation = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:s/o|d/o|w/o|c/o|son[ ]of|daughter[ ]of|wife[ ]of|care[ ]of)[ ]{1,2}(?<v>" + Tokens + ")");

    // COMMON-WP01 D1: a SURNAME that begins with a lower-case particle ("Surname: van der Berg"): the label names a surname, the first word is a particle and a capitalised word follows.
    private static readonly Regex SurnameLed = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:last[ ]name|surname)" + InPatterns.GapReq + "(?<v>(?:" + GlobalNameParticles.Alternation + "[ ])+" + Tokens + ")");

    private static readonly Regex Role = InPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:applicant|customer|patient|beneficiary|nominee|cardholder)" + InPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Generic = InPatterns.Make(@"(?<![\p{L}\p{N}_])(?i:name)" + InPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Honorific = InPatterns.Make(@"(?<![\p{L}\p{N}.])(?:Mr|Mrs|Ms|Miss|Dr|Prof|Shri|Shree|Sri(?![ ]Lanka)|Smt|Shrimati|Kumari)\.?[ ](?<v>" + Tokens + ")");

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "PAN", "Aadhaar", "Aadhar", "UID", "UIDAI", "VID", "TAN", "GSTIN", "EPIC", "DL", "Passport", "Mobile", "Mob", "Phone", "Tel", "Contact", "WhatsApp", "Email", "E-mail",
        "Address", "DOB", "Date", "Account", "IFSC", "UPI", "VPA", "Bank", "Name", "Father", "Mother", "Pincode", "PIN", "Flat", "House", "Plot", "Road", "Street", "Voter",
        "Licence", "License", "Driving", "Branch", "Customer", "Applicant",
    };

    // "S" of "S/o": one capital letter followed by "/o" starts a relation word, it is not part of the name before it.
    private static bool IsRelationWord(string token, string text, int after) =>
        token.Length == 1 && token[0] is 'S' or 'D' or 'W' or 'C' && after + 1 < text.Length && text[after] == '/' && text[after + 1] is 'o' or 'O';

    private static void Add(List<InHit> hits, Regex pattern, string text, int minimumWords, RiskLevel level, bool led = false)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            // Keep the leading words up to the first one that names another field.
            string value = v.Value;
            int end = 0, pos = 0, words = 0;
            while (pos < value.Length)
            {
                int next = value.IndexOf(' ', pos);
                string token = next < 0 ? value[pos..] : value[pos..next];
                int after = v.Index + (next < 0 ? value.Length : next);
                if (Stop.Contains(token) || GlobalNameParticles.StartsNextField(token, words > 0, text, after) || (after < text.Length && text[after] is ':' or '=') || IsRelationWord(token, text, after)) break;
                end = next < 0 ? value.Length : next;
                words++;
                if (next < 0) break;
                pos = next + 1;
            }

            end = GlobalNameParticles.TrimTrailing(value, end, out int dropped);
            words -= dropped;
            if (led && GlobalNameParticles.AllParticles(value[..end])) continue;
            if (words < minimumWords) continue;
            hits.Add(new InHit(v.Index, end, value[..end], level, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }
    }

    internal static IReadOnlyList<InHit> Scan(string text)
    {
        var hits = new List<InHit>();
        Add(hits, Specific, text, 1, RiskLevel.Level2);
        Add(hits, Relation, text, 1, RiskLevel.Level2);
        Add(hits, Role, text, 2, RiskLevel.Level2);
        Add(hits, SurnameLed, text, 1, RiskLevel.Level2, led: true);
        Add(hits, Generic, text, 1, RiskLevel.Level1);       // Level 1 + Medium = the user is asked (Low would be a Bypass)
        Add(hits, Honorific, text, 1, RiskLevel.Level1);
        return InHits.Merge(hits);
    }
}
