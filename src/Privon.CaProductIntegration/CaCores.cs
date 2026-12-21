using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.CaProductIntegration;

// PRIVON 0.4.5 (CA-WP01) -- the Canada detection cores. Pure functions over the RAW text that return spans in raw UTF-16 coordinates (this pack folds nothing). Nothing here
// reads settings, storage, the clock or the network; the only embedded data is the list of Canadian geographic area codes read from CNAC (docs/ca-pack.md).
//
// DESIGN RULES (docs/ca-pack.md; enforced by tests):
//   * A digit run is never a Canadian identifier because of its length. Without a label only shapes that carry their own evidence are read: a telephone number with a Canadian
//     area code, an address that ends in a valid postal code, a postal code in upper case with its space (as a question), and nine digits in groups of three that pass the Luhn
//     check (as a question).
//   * English and French (Latin script, accents) and ASCII digits only. Text in other scripts is never an error: it simply is not read.
//   * A format or check rule that no official text could be read for is never invented: the passport, the provincial health number, the driver's licence number and the bank
//     account are read only behind a label, and the reading is wide (a length and a character class, no provincial format). The Luhn check (second-hand) never hides a value:
//     it only lets an unlabelled SIN be ASKED about.
//   * Every pattern is bounded and the matching is linear. An exception (a match timeout) is never caught: a scan that failed must not look like "nothing found".
//
// OFFICIAL BASIS AND ITS LIMITS: docs/ca-pack.md.
internal static class CaPatterns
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

    /// <summary>
    /// One more group of digits after a separator inside a labelled value (a licence, a health number, an account number). After a HYPHEN the group is part of the value
    /// (a group such as "-2012-" inside a hyphenated number is not a year). After a BLANK a group that starts a date ("2026/05/30", "2026-05-30", "2026.05.30") or is followed
    /// by a date or time separator and more digits ("/05", ":30", ".30") belongs to the next token, not to the value.
    /// </summary>
    public static string MoreDigits(int min, int max, bool refuseDayOrCount = true) =>
        "(?:" + Hy + "[0-9]{" + min + "," + max + "}(?![0-9])|" + Blank + @"(?!(?:19|20)[0-9]{2}[\-/.:][0-9]{1,2})" +
        (refuseDayOrCount ? "(?![0-9]{1,2}" + Blank + MonthOrClock + ")" : string.Empty) + "[0-9]{" + min + "," + max + @"}(?![0-9]|[/:.][0-9]))";

    // Adjacent information that is NOT part of a number or an address (the contract fixed for the UK pack: a replaced span is the value and nothing else). Closed lists, no data
    // set: the months in English and French (written out), the common count and unit words, and a.m./p.m. A one- or two-digit group (or a civic number) followed by one of these
    // is a day, a count or a time, not a group of the value. A capital word after it (a street named March Road, 5 Items Lane) keeps the reading of an address.
    private const string MonthWord =
        @"(?:january|february|march|april|may|june|july|august|september|october|november|december|janvier|f(?:é|e\p{M}?)vrier|mars|avril|mai|juin|juillet|ao(?:û|u\p{M}?)t|" +
        @"septembre|octobre|novembre|d(?:é|e\p{M}?)cembre)";

    private const string CountWordList =
        @"(?:items?|people|persons?|pieces?|pcs|units?|boxes|box|pages?|copies|orders?|days?|hours?|hrs?|minutes?|mins?|weeks?|months?|years?|yrs?|kg|lbs?|km|times|articles?|" +
        @"personnes?|pi(?:è|e\p{M}?)ces?|jours?|heures?|semaines?|mois|ans|exemplaires?|unit(?:é|e\p{M}?)s?)";

    private const string ClockWordList = @"(?:a\.?m\.?|p\.?m\.?)";

    // A street-type word after a month or count word makes it the NAME of a street ("5 may street", "12 mars rue"): an address, not a date or a count. A closed list.
    private const string StreetTypeWordList =
        @"(?:street|st|avenue|ave|av|road|rd|boulevard|blvd|boul|drive|dr|lane|ln|court|ct|crescent|cres|way|place|pl|terrace|trail|circle|highway|hwy|parkway|pkwy|square|sq|" +
        @"rue|chemin|route|rang|impasse|promenade|sentier|mont(?:é|e\p{M}?)e|c(?:ô|o\p{M}?)te|all(?:é|e\p{M}?)e)";

    /// <summary>A month name (case-insensitive, whole word).</summary>
    public const string MonthName = "(?i:" + MonthWord + @")(?![\p{L}\p{M}])";

    /// <summary>A count or unit word (case-insensitive, whole word).</summary>
    public const string CountName = "(?i:" + CountWordList + @")(?![\p{L}\p{M}])";

    /// <summary>a.m. or p.m. (case-insensitive, whole word).</summary>
    public const string ClockName = "(?i:" + ClockWordList + @")(?![\p{L}\p{M}])";

    /// <summary>A count or unit word, or a.m. / p.m.</summary>
    public const string CountOrClock = "(?:" + CountName + "|" + ClockName + ")";

    /// <summary>A month name or a.m. / p.m.: a day or an hour, never the last group of an identifier.</summary>
    public const string MonthOrClock = "(?:" + MonthName + "|" + ClockName + ")";

    /// <summary>A street-type word (whole word, case-insensitive).</summary>
    public const string StreetTypeName = "(?i:" + StreetTypeWordList + @")(?![\p{L}\p{M}])";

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

internal readonly record struct CaHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence)
{
    /// <summary>Position, length and classification only: the canonical value is personal data and is never printed.</summary>
    public override string ToString() => $"CaHit {{ Start = {Start}, Length = {Length}, Level = {Level} }}";
}

internal static class CaHits
{
    /// <summary>Drops a later hit that overlaps an earlier one (hits are produced strongest-first), then returns the rest in position order. Linear in the covered length.</summary>
    public static IReadOnlyList<CaHit> Merge(List<CaHit> strongestFirst)
    {
        var kept = new List<CaHit>(strongestFirst.Count);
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
        List<CaHit> hits, Regex pattern, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            if (v.Success && canonical(v.Value) is { } c) hits.Add(new CaHit(v.Index, v.Length, c, level, confidence, evidence));
        }
    }

    private static readonly Regex TrailingGroup = new(@"[ \u00A0\u202F][0-9]{1,2}$", RegexOptions.CultureInvariant, CaPatterns.Timeout);

    private static readonly Regex CountWordAfter = new(@"\G[ \u00A0\u202F]{1,2}" + CaPatterns.CountName, RegexOptions.CultureInvariant, CaPatterns.Timeout);

    private static bool HasHyphen(string value)
    {
        foreach (char c in value)
        {
            if (c == '-' || (c >= '\u2010' && c <= '\u2015') || c == '\u2212') return true;
        }

        return false;
    }

    /// <summary>
    /// The reading of one labelled value (the "v" group of a match). A last group of one or two digits followed by a count or unit word ("12 people") may be the last group of the
    /// value or a count: the input is ambiguous, so it stays in the value (it is protected, not cut, as for the UK pack), unless the value cannot hold it (<paramref name="canonical"/>
    /// rejects the whole) or the groups before it are written with a hyphen (a blank after a hyphenated number starts something else). Then the group is the next information.
    /// </summary>
    private static CaHit? Read(Group v, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        string value = v.Value;
        string? whole = canonical(value);
        var tail = TrailingGroup.Match(value);
        if (tail.Success && CountWordAfter.IsMatch(text, v.Index + v.Length))
        {
            string cut = value[..tail.Index];
            if ((whole is null || HasHyphen(cut)) && canonical(cut) is { } c) return new CaHit(v.Index, cut.Length, c, level, confidence, evidence);
        }

        return whole is { } w ? new CaHit(v.Index, v.Length, w, level, confidence, evidence) : null;
    }

    /// <summary>
    /// Like <see cref="Add"/> for a labelled value whose last group may be refused because a day or an hour follows it (<paramref name="pattern"/>, see
    /// <see cref="CaPatterns.MoreDigits"/>). When that refusal leaves a value <paramref name="canonical"/> does not accept (too few digits), the input is ambiguous and is protected,
    /// not cut and not dropped: <paramref name="plain"/> (the same pattern without the refusal) is used for that label only. The two-digit count rule is in <see cref="Read"/>.
    /// </summary>
    public static void AddCutOrWhole(
        List<CaHit> hits, Regex pattern, Regex plain, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        var cutAt = new HashSet<int>();
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            if (v.Success && Read(v, text, canonical, level, confidence, evidence) is { } hit)
            {
                hits.Add(hit);
                cutAt.Add(m.Index);
            }
        }

        foreach (Match m in plain.Matches(text))
        {
            var v = m.Groups["v"];
            if (!cutAt.Contains(m.Index) && v.Success && Read(v, text, canonical, level, confidence, evidence) is { } hit) hits.Add(hit);
        }
    }

    /// <summary>
    /// A value this text has already identified is the same value wherever else it stands (grouped or together, also in a file name), so it takes the same level and the same
    /// canonical value: it is neither asked about twice nor left in clear. <paramref name="finder"/> must expose the written value as group "v"; <paramref name="canonical"/>
    /// reduces what it finds to the canonical form (null: not this kind of value).
    /// </summary>
    public static void Repeat(List<CaHit> hits, string text, Regex finder, Func<string, string?> canonical, Func<CaHit, bool> identifying)
    {
        Dictionary<string, CaHit>? known = null;
        foreach (var hit in hits)
        {
            if (identifying(hit)) (known ??= new Dictionary<string, CaHit>(StringComparer.Ordinal)).TryAdd(hit.Canonical, hit);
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
/// Social Insurance Number: a nine-digit identifier (ESDC; a SIN that starts with 9 is a temporary resident's). Behind a label (SIN, Social Insurance Number, NAS, numéro d'assurance
/// sociale) nine digits written together or in groups of three are Level 3 without any check. Nine digits in groups of three with no label are read only when the Luhn check digit
/// is right (a second-hand rule, see docs/ca-pack.md) and only as a question (Level 1): about one in ten random groups passes. Nine digits written together with no label are not
/// read. The placeholder of nine zeros passes the Luhn check but is never asked about.
/// </summary>
public static class CaSin
{
    private const string Grouped = "[0-9]{3}" + CaPatterns.SepLoose + "[0-9]{3}" + CaPatterns.SepLoose + "[0-9]{3}";

    private const string LongLabel =
        @"(?:social[ ]insurance(?:[ ](?:number|no\.?|num\.?))?|num(?:é|e\p{M}?)ro[ ]d['’]assurance[ ]sociale|no\.?[ ]d['’]assurance[ ]sociale|n°[ ]d['’]assurance[ ]sociale)";

    // "SIN" is also an English word and "NAS" a storage device: the short labels need a real separator, except in upper case (see LabelledUpper).
    private const string ShortLabel = @"(?:S\.I\.N\.?|SIN|NAS)";

    private static readonly Regex LabelledLong = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + LongLabel + CaPatterns.GapOpt + CaPatterns.Start + "(?<v>" + Grouped + "|[0-9]{9})" + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShort = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + ShortLabel + CaPatterns.GapReq + CaPatterns.Start + "(?<v>" + Grouped + "|[0-9]{9})" + CaPatterns.End, ignoreCase: true);

    // Upper case only ("sin" is an English word): the label followed by blanks alone is enough.
    private static readonly Regex LabelledUpper = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + ShortLabel + @"[ ]{1,2}" + CaPatterns.Start + "(?<v>" + Grouped + "|[0-9]{9})" + CaPatterns.End);

    // Nine digits in groups of three with ONE separator style. Not part of a longer grouped run, a path, an address, a currency amount.
    private static readonly Regex Unlabelled = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_@+#/\\\p{Sc}])(?<!\p{N}[.\-])(?<![0-9]" + CaPatterns.Sep + ")" +
        @"(?<v>[0-9]{3}(?<s>" + CaPatterns.Sep + ")[0-9]{3}\\k<s>[0-9]{3})" +
        @"(?![\p{L}\p{N}])(?![.\-]\p{N})(?!" + CaPatterns.Sep + "[0-9]{3}(?![0-9]))");

    private static readonly Regex AnyNine = CaPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + CaPatterns.Sep + @")(?=(?<v>[0-9]{3}" + CaPatterns.Sep + "?[0-9]{3}" + CaPatterns.Sep + "?[0-9]{3})(?![0-9]))");

    /// <summary>Nine digits with a valid Luhn check digit (the second-hand rule; no official text that could be read states it).</summary>
    public static bool IsValid(string? nineDigits)
    {
        if (!CaPatterns.AllDigits(nineDigits, 9)) return false;
        int sum = 0;
        for (int i = 0; i < 9; i++)
        {
            int d = nineDigits![i] - '0';
            if (i % 2 == 1)
            {
                d *= 2;
                if (d > 9) d -= 9;
            }

            sum += d;
        }

        return sum % 10 == 0;
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        CaHits.Add(hits, LabelledLong, text, CaPatterns.Digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        CaHits.Add(hits, LabelledShort, text, CaPatterns.Digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        CaHits.Add(hits, LabelledUpper, text, CaPatterns.Digits, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        CaHits.Repeat(hits, text, AnyNine, v => CaPatterns.Digits(v) is { Length: 9 } d ? d : null, h => h.Level == RiskLevel.Level3);
        CaHits.Add(hits, Unlabelled, text, v => CaPatterns.Digits(v) is { } d && d != "000000000" && IsValid(d) ? d : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);
        return CaHits.Merge(hits);
    }
}

/// <summary>Passport number: no official format could be read, so it is read only behind a label (passport, passeport, numéro de passeport) as a token of 7 to 10 letters and digits (up to three letters, five to nine digits, up to three letters).</summary>
public static class CaPassport
{
    private static readonly Regex Labelled = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:passport|passeport|num(?:é|e\p{M}?)ro[ ]de[ ]passeport)" + CaPatterns.GapOpt + CaPatterns.Start +
        "(?<v>(?=[A-Za-z0-9]{7,10}(?![A-Za-z0-9]))[A-Za-z]{0,3}[0-9]{5,9}[A-Za-z]{0,3})" + CaPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        CaHits.Add(hits, Labelled, text, CaPatterns.Compact, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return CaHits.Merge(hits);
    }
}

/// <summary>
/// Provincial health insurance number: no official format could be read, so no provincial format is claimed. Behind a label (health card / number, medicare card, OHIP, PHN, RAMQ,
/// AHCIP, carte d'assurance maladie …) up to four letters, 8 to 12 digits (together, or in groups of two to six) and an optional version code of one or two capital letters.
/// </summary>
public static class CaHealthCard
{
    // Capital letters that are an ordinary English or French word ("ON file", "IN stock", "AT the door") are the next word, not a version code, when text follows them.
    private const string NotAWord =
        @"(?<!(?<![A-Za-z])(?:A|I|ON|IN|AT|OF|TO|IS|AS|BY|OR|IF|NO|SO|AN|DO|GO|UP|US|WE|BE|MY|ME|HE|IT|AM|DE|DU|LE|LA|EN|ET|OU|AU|UN))";

    private static string Value(bool cut) =>
        "(?<v>(?:[A-Za-z]{4}[ -]?)?(?:[0-9]{8,12}|[0-9]{2,6}(?:" + CaPatterns.MoreDigits(2, 6, cut) + "){1,3})(?:" + CaPatterns.Sep + "?(?-i:[A-Z]{1,2})(?:(?!" + CaPatterns.Blank + @"[\p{L}\p{N}])|" + NotAWord + "))?)";

    private const string Long =
        @"(?:health(?:[ ](?:insurance|care))?[ ](?:card|number|no|num)\b\.?(?:[ ](?:number|no|num)\b\.?)?|medicare[ ](?:card|number|no)\b\.?|personal[ ]health[ ]number|" +
        @"(?:OHIP|RAMQ)(?:[ ](?:card|number|no\.?))?|PHN|AHCIP|carte[ ](?:d['’]assurance[ ]maladie|soleil)|num(?:é|e\p{M}?)ro[ ]d['’]assurance[ ]maladie|assurance[ ]maladie)";

    private const string Short = @"(?:MSP|NAM)";

    private static readonly Regex LabelledLong = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Long + CaPatterns.GapOpt + CaPatterns.Start + Value(true) + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledLongWhole = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Long + CaPatterns.GapOpt + CaPatterns.Start + Value(false) + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShort = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Short + CaPatterns.GapReq + CaPatterns.Start + Value(true) + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShortWhole = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Short + CaPatterns.GapReq + CaPatterns.Start + Value(false) + CaPatterns.End, ignoreCase: true);

    private static string? Accepted(string written)
    {
        int digits = CaPatterns.Digits(written).Length;
        return digits is >= 8 and <= 12 ? CaPatterns.Compact(written) : null;
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        CaHits.AddCutOrWhole(hits, LabelledLong, LabelledLongWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        CaHits.AddCutOrWhole(hits, LabelledShort, LabelledShortWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return CaHits.Merge(hits);
    }
}

/// <summary>
/// Driver's licence number: no official provincial format could be read, so none is claimed. Behind a label (driver's / driving licence or license, licence number, DL, permis de
/// conduire, numéro de permis) up to five letters (attached or after a hyphen) and 5 to 15 digits in groups of two to nine separated by a space or a hyphen.
/// </summary>
public static class CaDrivingLicence
{
    private static string Value(bool cut) => "(?<v>[A-Za-z]{0,5}-?(?:[0-9]{2,9}(?:" + CaPatterns.MoreDigits(2, 9, cut) + "){1,4}|[0-9]{5,15}))";

    private const string Long =
        @"(?:(?:driver(?:['’]s|s)?|driving)[ ]licen[cs]e(?:[ ](?:card|no\.?|number|num\.?))?|licen[cs]e[ ](?:no\.?|number|num\.?)|" +
        @"permis[ ]de[ ]conduire(?:[ ](?:no\.?|num(?:é|e\p{M}?)ro))?|num(?:é|e\p{M}?)ro[ ]de[ ]permis)";

    private static readonly Regex LabelledLong = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Long + CaPatterns.GapOpt + CaPatterns.Start + Value(true) + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledLongWhole = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Long + CaPatterns.GapOpt + CaPatterns.Start + Value(false) + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShort = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:DL|D/L)" + CaPatterns.GapReq + CaPatterns.Start + Value(true) + CaPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShortWhole = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:DL|D/L)" + CaPatterns.GapReq + CaPatterns.Start + Value(false) + CaPatterns.End, ignoreCase: true);

    private static string? Accepted(string written)
    {
        int digits = CaPatterns.Digits(written).Length;
        return digits is >= 5 and <= 15 ? CaPatterns.Compact(written) : null;
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        CaHits.AddCutOrWhole(hits, LabelledLong, LabelledLongWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        CaHits.AddCutOrWhole(hits, LabelledShort, LabelledShortWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return CaHits.Merge(hits);
    }
}

/// <summary>
/// Bank account number: 5 to 20 digits (together, or in up to four groups of 2 to 12) behind an account label. No official length rule could be read. The transit number (five
/// digits), the institution number (three digits) and the nine-digit CACPA routing code are public branch identifiers (Payments Canada) and are NOT read. A date is not an account.
/// </summary>
public static class CaBankAccount
{
    private static string Value(bool cut) => "(?<v>[0-9]{5,20}|[0-9]{2,12}(?:" + CaPatterns.MoreDigits(2, 12, cut) + "){1,3})";

    private static readonly Regex Strong = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:a/c|acct\.?|(?:chequing|checking|cheque|savings|current|bank|deposit)[ ]account|account[ ](?:no|number|num)\b\.?|" +
        @"num(?:é|e\p{M}?)ro[ ]de[ ]compte|no\.?[ ]de[ ]compte|n°[ ]de[ ]compte|compte[ ](?:ch(?:è|e\p{M}?)ques?|d['’](?:é|e\p{M}?)pargne|bancaire))" + CaPatterns.GapOpt +
        CaPatterns.Start + Value(true) + CaPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex StrongWhole = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:a/c|acct\.?|(?:chequing|checking|cheque|savings|current|bank|deposit)[ ]account|account[ ](?:no|number|num)\b\.?|" +
        @"num(?:é|e\p{M}?)ro[ ]de[ ]compte|no\.?[ ]de[ ]compte|n°[ ]de[ ]compte|compte[ ](?:ch(?:è|e\p{M}?)ques?|d['’](?:é|e\p{M}?)pargne|bancaire))" + CaPatterns.GapOpt +
        CaPatterns.Start + Value(false) + CaPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex Bare = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:account|compte)" + CaPatterns.GapReq + CaPatterns.Start + Value(true) + CaPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex BareWhole = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:account|compte)" + CaPatterns.GapReq + CaPatterns.Start + Value(false) + CaPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex DateShape = CaPatterns.Make(@"^(?:19|20)[0-9]{2}" + CaPatterns.Sep + "(?:0[1-9]|1[0-2])" + CaPatterns.Sep + @"(?:0[1-9]|[12][0-9]|3[01])$");

    private static string? Accepted(string written)
    {
        string digits = CaPatterns.Digits(written);
        if (digits.Length is < 5 or > 20) return null;
        return DateShape.IsMatch(written) ? null : digits;
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        CaHits.AddCutOrWhole(hits, Strong, StrongWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        CaHits.AddCutOrWhole(hits, Bare, BareWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return CaHits.Merge(hits);
    }
}

/// <summary>
/// Canadian telephone numbers (North American Numbering Plan: NPA-NXX-XXXX, N = 2-9 for the area code and the exchange code, CNAC). Read only when the area code is one of the
/// Canadian geographic area codes listed by CNAC (embedded): the U.S. pack reads only U.S. area codes, so a number is never read by both. "+1" or "1" and the number in the
/// usual groupings; the same groupings without the country code; ten compact digits only with "+1" or behind a phone label. A bare run of ten digits is not read.
/// </summary>
public static class CaPhone
{
    /// <summary>The 58 Canadian geographic area codes read from the CNAC "CO code status" page on 2026-12-18. Non-geographic codes are not included.</summary>
    internal static readonly HashSet<string> AreaCodes = new(StringComparer.Ordinal)
    {
        "204", "226", "236", "249", "250", "257", "263", "273", "289", "306", "343", "354", "365", "367", "368", "382", "403", "416", "418", "428",
        "431", "437", "438", "450", "468", "474", "506", "514", "519", "548", "568", "579", "581", "584", "587", "604", "613", "639", "647", "672",
        "683", "705", "709", "742", "753", "778", "780", "782", "807", "819", "825", "851", "867", "873", "879", "902", "905", "942",
    };

    private static string Grouped(string group) =>
        @"(?:\([0-9]{3}\)[ ]?[0-9]{3}[ \-.]?[0-9]{4}|[0-9]{3}[ ][0-9]{3}-[0-9]{4}|[0-9]{3}(?<" + group + @">[ \-.])[0-9]{3}\k<" + group + @">[0-9]{4})";

    private const string Ext = @"(?:[ ]?(?i:ext\.?|extension|poste|x|#)[ ]?[0-9]{1,6})?";

    // Left boundary: not glued into a longer digit / hyphen / dot / plus run (a number is also not the tail of a word).
    private static readonly Regex Unlabelled = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_+.\-])(?<!\+[0-9]{1,3}[ \-.]?)(?<v>(?:\+1[ \-.]?(?:" + Grouped("a") + @"|[0-9]{10})|1[ \-.]" + Grouped("b") + "|" + Grouped("c") + ")" + Ext + ")" + @"(?![\p{L}\p{N}])(?![.\-]\p{N})");

    private const string Label =
        @"(?:mobile|mob|phone|tel|telephone|t(?:é|e\p{M}?)l(?:é|e\p{M}?)phone|t(?:é|e\p{M}?)l|cell|cellulaire|fax|t(?:é|e\p{M}?)l(?:é|e\p{M}?)copieur|contact|whatsapp|call)(?:[ ](?:no|number|num)\.?)?\.?";

    private static readonly Regex Labelled = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Label + CaPatterns.GapOpt + @"(?<![\p{N}])(?<v>(?:\+?1[ \-.]?)?(?:" + Grouped("d") + @"|[0-9]{10})" + Ext + ")" + @"(?![\p{L}\p{N}])(?![.\-]\p{N})",
        ignoreCase: true);

    // The ten digits of the number inside what was written (the extension is cut off first).
    internal static string? Canonical(string written)
    {
        int ext = -1;
        string body = written;
        // an extension starts at the first letter, '#' (it never contains a ")" or the digits of the number itself)
        for (int i = 0; i < written.Length; i++)
        {
            if (char.IsLetter(written[i]) || written[i] == '#')
            {
                ext = i;
                break;
            }
        }

        string suffix = string.Empty;
        if (ext >= 0)
        {
            body = written[..ext];
            string extDigits = CaPatterns.Digits(written[ext..]);
            if (extDigits.Length == 0) return null;
            suffix = "x" + extDigits;
        }

        string digits = CaPatterns.Digits(body);
        if (digits.Length == 11 && digits[0] == '1') digits = digits[1..];
        if (digits.Length != 10) return null;
        if (!AreaCodes.Contains(digits[..3]) || digits[3] < '2' || digits[3] > '9') return null;
        return "+1" + digits + suffix;
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        CaHits.Add(hits, Labelled, text, Canonical, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC);
        CaHits.Add(hits, Unlabelled, text, Canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S);
        return CaHits.Merge(hits);
    }
}

/// <summary>
/// Address on one line or a few: a start (a civic number with an optional unit prefix, a postal box, a rural route, general delivery), up to ten words or parts separated by
/// spaces, commas, hyphens or a line break, and a VALID postal code (Canada Post / Statistics Canada: ANA NAN, never D F I O Q U, never W or Z first). The span runs from the start
/// to the end of the postal code; without a valid postal code there is no address. A postal code alone is read only behind a postal-code label or, in upper case with its space,
/// as a question (Level 1). No postal, province or street-type database is embedded; the province is an ordinary word of the address.
/// </summary>
public static class CaAddress
{
    private const string PostalCode = @"[ABCEGHJ-NPRSTVXY][0-9][ABCEGHJ-NPRSTV-Z][  ]?[0-9][ABCEGHJ-NPRSTV-Z][0-9]";

    // A civic number (also "5-123", "12A") with an optional unit prefix ("Apt 5 - ", "Unit 5, ", "Bureau 200 - "); a postal box; a rural route; general delivery.
    private const string Civic = @"[0-9]{1,6}[A-Za-z]?(?:[ ]?[\-–][ ]?[0-9]{1,6}[A-Za-z]?)?";

    // A number written after the word order, invoice, reference, ticket, quantity or page is not a civic number, unless a capital word follows it (Order 12 Main St: ambiguous, protected).
    private const string NumberLabelBefore =
        @"(?:(?<!(?<![\p{L}\p{M}])(?i:order|invoice|ref|reference|ticket|qty|quantity|page|commande|facture|billet|r(?:é|e\p{M}?)f(?:é|e\p{M}?)rence|quantit(?:é|e\p{M}?))[ ]{1,2}#?)|(?=[0-9]{1,6}[A-Za-z]?[ ]{1,2}\p{Lu}))";

    private static readonly Regex Start = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_\p{Sc}#/\\])(?<!\p{N}[:.,\-])" + NumberLabelBefore + "(?:" +
        @"(?:(?:(?i:apt|apartment|app|appt|suite|ste|unit|bureau)\.?[ ]?#?|#)[A-Za-z0-9]{1,5}[ ]{0,2}[\-–,][ ]{0,2})?" + Civic + @"(?=[ ]{1,2}\p{L}|,[ ]{0,2}\p{L}|[ ]{1,2}[0-9]{1,6}[ ]{1,2}\p{L})" +
        @"|(?i:p\.?[ ]?o\.?[ ]?box|postal[ ]box|c\.?[ ]?p\.?|bo[iî]te[ ]postale)[ ]{0,2}[0-9]{1,6}(?![\p{L}\p{N}])" +
        @"|(?i:r\.?r\.?|rural[ ]route)[ ]{0,2}#?[0-9]{1,3}(?![\p{L}\p{N}])" +
        @"|(?i:general[ ]delivery|poste[ ]restante)(?![\p{L}\p{N}]))");

    private static readonly Regex PostalTail = CaPatterns.Make(
        @"\G(?:[ ]{0,2},?[ ]{0,2}(?:\r?\n[ \t]{0,6})?|[ ]{0,2}[\-–][ ]{0,2})(?<p>(?i:" + PostalCode + @"))(?![\p{L}\p{N}])(?![.\-]\p{N})");

    // A word of the address: letters (accents allowed), digits, a few joiners; a full stop only after an abbreviation of one to four letters ("St.", "Ave.", "boul.").
    private static readonly Regex Part = CaPatterns.Make(
        @"\G(?:[ ]{1,2}|[ ]{0,2},[ ]{0,2}(?:\r?\n[ \t]{0,6})?|[ ]{0,2}\r?\n[ \t]{0,6}|[ ]{0,2}[\-–][ ]{0,2})" +
        @"(?<w>\(?[\p{L}\p{N}][\p{L}\p{M}\p{N}'’#&/\-]{0,30}\)?(?:(?<=(?<!\p{L})\p{L}{1,4})\.)?)");

    private static readonly Regex LabelledPostal = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:postal[ ]code|post[ ]code|postcode|code[ ]postal)" + CaPatterns.GapOpt + CaPatterns.Start + "(?<v>" + PostalCode + ")" + CaPatterns.End, ignoreCase: true);

    // Upper case with its one space, as Canada Post prints it. Not a part of a longer token, a path, a file name.
    private static readonly Regex UpperPostal = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_#/\\.\-@])(?<v>[ABCEGHJ-NPRSTVXY][0-9][ABCEGHJ-NPRSTV-Z][  ][0-9][ABCEGHJ-NPRSTV-Z][0-9])(?![\p{L}\p{N}])(?![.\-]\p{N})");

    private const int MaxParts = 10;

    // What follows a would-be civic number: a month name (the number is a day, 1 to 31), or a count or unit word or a.m./p.m. (the number is a count or a time). That reading holds
    // unless the next word makes it a street: a capital word (March Road, 5 Items Lane) or a street-type word (5 may street). A street phrase closed by a comma, a semicolon or a line
    // break stays an address. When it is not closed ("12 March street fair at 123 Main St") and another civic number of its own (not a unit) starts an address before the same postal
    // code, the first number is the date or count. A day number above 31 and a number glued to anything else are not read as dates.
    private const string StreetTail =
        @"(?<street>[ ]{1,2}(?:\p{Lu}[\p{L}\p{M}'’\-]*|" + "StreetTypeName" + @")(?<closed>[ ]{0,2}(?:[,;]|\r?\n|\z))?)?";

    private static readonly Regex MonthAfter = CaPatterns.Make(@"\G[ ]{1,2}" + CaPatterns.MonthName + StreetTail.Replace("StreetTypeName", CaPatterns.StreetTypeName));

    private static readonly Regex CountAfter = CaPatterns.Make(@"\G[ ]{1,2}" + CaPatterns.CountOrClock + StreetTail.Replace("StreetTypeName", CaPatterns.StreetTypeName));

    private static readonly Regex LastNumber = CaPatterns.Make(@"[0-9]{1,6}$");

    // A number written after one of these words is a unit or a box, not the civic number of another address.
    private static readonly Regex UnitLabelBefore = CaPatterns.Make(@"(?:(?<![\p{L}\p{M}])(?i:apt|apartment|app|appt|suite|ste|unit|bureau|no|n°|local|floor|fl|étage|etage|bldg|building|room|rm|hwy|highway|route|rte|autoroute)\.?[ ]?#?|#)$");

    // A later start that is a box, a rural route or general delivery is not the civic number of another address.
    private static readonly Regex BoxStart = CaPatterns.Make(@"^(?i:p\.?[ ]?o\.?[ ]?box|postal[ ]box|c\.?[ ]?p\.?|bo[iî]te[ ]postale|r\.?r\.?|rural[ ]route|general[ ]delivery|poste[ ]restante)");

    // A word of a sentence (a word that starts in lower case) between the word that made the number a street and the later start: "street fair at 123 Main St".
    // Words that belong to a street name are not sentence words: French particles (de, du, des, la, le, les, l', d'), "of" and "the", directions and the street-type words.
    private static readonly Regex SentenceWord = CaPatterns.Make(
        @"(?<![\p{L}\p{M}])(?<!(?<![\p{L}\p{M}])(?i:de|du|des|la|le|les|l|d)(?:['’]|[ ]{1,2}))(?!(?i:(?:de|du|des|la|le|les|l|d|of|the|north|south|east|west|n|s|e|w|nord|sud|est|ouest)(?![\p{L}\p{M}]))|" +
        CaPatterns.StreetTypeName + @")\p{Ll}[\p{L}\p{M}]*");

    private enum StartKind { Address, DateCountOrTime, DateCountMadeAStreetByALooseWord }

    private static StartKind KindOf(Match after) =>
        !after.Groups["street"].Success ? StartKind.DateCountOrTime : after.Groups["closed"].Success ? StartKind.Address : StartKind.DateCountMadeAStreetByALooseWord;

    private static StartKind Classify(string text, Match start) => Classify(text, start, out _);

    private static StartKind Classify(string text, Match start, out int streetWordEnd)
    {
        streetWordEnd = -1;
        int at = start.Index + start.Length;
        var count = CountAfter.Match(text, at);
        if (count.Success)
        {
            streetWordEnd = count.Groups["street"].Success ? count.Groups["street"].Index + count.Groups["street"].Length : -1;
            return KindOf(count);
        }

        var month = MonthAfter.Match(text, at);
        if (!month.Success) return StartKind.Address;
        var number = LastNumber.Match(start.Value);
        if (!number.Success || int.Parse(number.Value, System.Globalization.CultureInfo.InvariantCulture) is < 1 or > 31) return StartKind.Address;
        streetWordEnd = month.Groups["street"].Success ? month.Groups["street"].Index + month.Groups["street"].Length : -1;
        return KindOf(month);
    }

    private static bool IsUnitNumber(string text, int index) =>
        UnitLabelBefore.IsMatch(text.Substring(Math.Max(0, index - 14), Math.Min(14, index)));

    /// <summary>
    /// True when a civic number of its own (not a unit, floor, route or box number) starts an address before <paramref name="end"/> AND a sentence word (a word that starts in lower
    /// case) stands between the word that made the first number a street (<paramref name="streetWordEnd"/>) and that later start. Without a sentence word the input is ambiguous
    /// ("5 May Street West 100", "12 mars rue Saint-Denis 15") and the whole reading stays.
    /// </summary>
    private static bool AnotherAddressStartsBefore(string text, List<Match> starts, int from, int end, int streetWordEnd)
    {
        for (int j = from + 1; j < starts.Count && starts[j].Index < end; j++)
        {
            var later = starts[j];
            if (Classify(text, later) == StartKind.DateCountOrTime || IsUnitNumber(text, later.Index) || BoxStart.IsMatch(later.Value)) continue;
            if (later.Index > streetWordEnd && SentenceWord.IsMatch(text.Substring(streetWordEnd, later.Index - streetWordEnd))) return true;
        }

        return false;
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        var starts = Start.Matches(text).Cast<Match>().ToList();
        for (int si = 0; si < starts.Count; si++)
        {
            var m = starts[si];
            var kind = Classify(text, m, out int streetWordEnd);
            if (kind == StartKind.DateCountOrTime) continue;
            int at = m.Index + m.Length;
            int end = -1;
            for (int parts = 0; parts <= MaxParts; parts++)
            {
                var tail = PostalTail.Match(text, at);
                if (tail.Success)
                {
                    end = tail.Index + tail.Length;
                    break;
                }

                var part = parts < MaxParts ? Part.Match(text, at) : Match.Empty;
                if (!part.Success) break;
                at = part.Index + part.Length;
            }

            if (end < 0) continue;
            if (kind == StartKind.DateCountMadeAStreetByALooseWord && AnotherAddressStartsBefore(text, starts, si, end, streetWordEnd)) continue;
            hits.Add(new CaHit(m.Index, end - m.Index, text.Substring(m.Index, end - m.Index).ToUpperInvariant(), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        CaHits.Add(hits, LabelledPostal, text, CaPatterns.Compact, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.SC);
        CaHits.Add(hits, UpperPostal, text, CaPatterns.Compact, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);
        return CaHits.Merge(hits);
    }
}

/// <summary>
/// Name next to an English or French label with a real separator, or after an honorific. Labels that name a person's name (full / first / last / given / family / maiden name,
/// surname, nom complet, nom de famille, prénom, "name of applicant" …) are Level 2; role words (applicant, customer, patient, titulaire …) need at least two words; a bare "name"
/// / "nom" and honorifics are only a question (Level 1). A name may carry accents, hyphens, apostrophes and the lower-case particles de, du, des, de la, la, le, van, von, di, da.
/// A name ends before the label of the next field. Names without a label or an honorific, and names in other scripts, are not read.
/// </summary>
public static class CaName
{
    // A name token never ends inside an identifier that goes on with letters and a digit; the look-ahead is bounded (30 characters) so that a long run of capitals stays linear.
    // A full stop is part of a token inside it (J.R.) or after a one- or two-letter abbreviation (J., Jr., Dr., St.). After a longer word it ends the sentence, not the name.
    private const string Token = @"(?:d['’])?\p{Lu}(?:[\p{L}\p{M}'’\-]|\.(?=\p{L})){0,24}(?:(?<=(?<![\p{L}\p{M}])(?:(?:\p{L}\p{M}*){1,2}|(?i:Mohd|Moh|Smt|Geo|Chas|Thos|Jas|Robt|Benj|Jno|Ste|Mme|Mlle|Mrs|Prof)))\.)?(?![\p{L}\p{M}]{0,30}\p{N})";

    private const string Tokens = Token + "(?:[  ](?:" + GlobalNameParticles.Alternation + "[ ])?" + Token + "){0,4}";

    private static readonly Regex Specific = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:full[ ]name|first[ ]name|last[ ]name|middle[ ]name|given[ ]names?|family[ ]name|legal[ ]name|maiden[ ]name|surname|" +
        @"(?:applicant|customer|client|patient|employee|beneficiary|member|cardholder|account[ ]holder|holder)(?:'s|’s)?[ ]name|" +
        @"name[ ]of[ ](?:the[ ])?(?:applicant|customer|client|account[ ]holder|cardholder|patient|beneficiary|employee|member)|" +
        @"nom[ ]complet|nom[ ]de[ ]famille|pr(?:é|e\p{M}?)noms?|nom[ ]et[ ]pr(?:é|e\p{M}?)nom|nom[ ]de[ ]jeune[ ]fille|nom[ ]l(?:é|e\p{M}?)gal|" +
        @"nom[ ]du[ ](?:client|titulaire|patient|membre|b(?:é|e\p{M}?)n(?:é|e\p{M}?)ficiaire|demandeur)|nom[ ]de[ ]la[ ](?:cliente|titulaire|patiente|demanderesse)|nom[ ]de[ ]l['’](?:employ(?:é|e\p{M}?)e?|abonn(?:é|e\p{M}?)e?))" +
        CaPatterns.GapReq + "(?<v>" + Tokens + ")");

    // COMMON-WP01 D1: a SURNAME that begins with a lower-case particle ("Surname: van der Berg"): the label names a surname, the first word is a particle and a capitalised word follows.
    private static readonly Regex SurnameLed = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:last[ ]name|family[ ]name|surname|nom[ ]de[ ]famille)" + CaPatterns.GapReq + "(?<v>(?:" + GlobalNameParticles.Alternation + "[ ])+" + Tokens + ")");

    private static readonly Regex Role = CaPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:applicant|customer|client|patient|beneficiary|cardholder|titulaire)" + CaPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Generic = CaPatterns.Make(@"(?<![\p{L}\p{N}_])(?i:name|nom)" + CaPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Honorific = CaPatterns.Make(@"(?<![\p{L}\p{N}.])(?:Mr|Mrs|Ms|Miss|Mx|Dr|Dre|Prof|Mme|Mlle|M(?=\.))\.?[ ](?<v>" + Tokens + ")");

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "SIN", "NAS", "Passport", "Passeport", "Phone", "Tel", "Tél", "Telephone", "Téléphone", "Cell", "Mobile", "Fax", "Contact", "WhatsApp", "Email", "E-mail", "Courriel",
        "Address", "Adresse", "DOB", "Date", "Account", "Compte", "Health", "Licence", "License", "Permis", "Postal", "Code", "Province", "Street", "Rue", "Name", "Nom", "Prénom",
        "OHIP", "PHN", "RAMQ", "DL", "Customer", "Client", "Applicant", "Patient", "Titulaire", "Card", "Carte",
    };

    private static void Add(List<CaHit> hits, Regex pattern, string text, int minimumWords, RiskLevel level, bool led = false)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            // Keep the leading words up to the first one that names another field.
            string value = v.Value;
            int end = 0, pos = 0, words = 0;
            while (pos < value.Length)
            {
                int next = value.IndexOfAny([' ', ' '], pos);
                string token = next < 0 ? value[pos..] : value[pos..next];
                int after = v.Index + (next < 0 ? value.Length : next);
                if (Stop.Contains(token) || GlobalNameParticles.StartsNextField(token, words > 0, text, after) || (after < text.Length && text[after] is ':' or '=')) break;
                end = next < 0 ? value.Length : next;
                words++;
                if (next < 0) break;
                pos = next + 1;
            }

            end = GlobalNameParticles.TrimTrailing(value, end, out int dropped);
            words -= dropped;
            if (led && GlobalNameParticles.AllParticles(value[..end])) continue;
            if (words < minimumWords) continue;
            hits.Add(new CaHit(v.Index, end, value[..end], level, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }
    }

    internal static IReadOnlyList<CaHit> Scan(string text)
    {
        var hits = new List<CaHit>();
        Add(hits, Specific, text, 1, RiskLevel.Level2);
        Add(hits, Role, text, 2, RiskLevel.Level2);
        Add(hits, SurnameLed, text, 1, RiskLevel.Level2, led: true);
        Add(hits, Generic, text, 1, RiskLevel.Level1);       // Level 1 + Medium = the user is asked (Low would be a Bypass)
        Add(hits, Honorific, text, 1, RiskLevel.Level1);
        return CaHits.Merge(hits);
    }
}
