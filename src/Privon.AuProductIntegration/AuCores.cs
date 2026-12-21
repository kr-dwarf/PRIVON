using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.AuProductIntegration;

// PRIVON 0.4.6 (AU-WP01) -- the Australia detection cores. Pure functions over the RAW text that return spans in raw UTF-16 coordinates (this pack folds nothing). Nothing here
// reads settings, storage, the clock or the network; the only embedded data is the state/postcode table (Australia Post, 2017) and the closed word lists named in docs/au-pack.md.
//
// DESIGN RULES (docs/au-pack.md; enforced by tests):
//   * A digit run is never an Australian identifier because of its length. Without a label only shapes that carry their own evidence are read: a telephone number with an
//     Australian prefix, an address that ends in a valid state and postcode, a state and postcode in upper case (as a question), nine digits in groups of three that pass the TFN
//     check and ten digits in groups of four, five and one that pass the Medicare check (as questions).
//   * English (Latin script) and ASCII digits only. Text in other scripts is never an error: it simply is not read.
//   * A format or check rule that no official text could be read for is never invented: the TFN check and the Medicare check are second-hand and only let an unlabelled value be
//     ASKED about; the passport, the driver licence number and the bank account are read only behind a label, and the reading is wide.
//   * The text next to a value is never part of it (the UK/Canada contract): a date, a count, a time, an order number or a sentence word stays as written.
//   * Every pattern is bounded and the matching is linear. An exception (a match timeout) is never caught: a scan that failed must not look like "nothing found".
//
// OFFICIAL BASIS AND ITS LIMITS: docs/au-pack.md.
internal static class AuPatterns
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
        @"(?:street|st|avenue|ave|av|road|rd|boulevard|blvd|bvd|drive|dr|lane|ln|court|ct|crescent|cres|close|cl|way|place|pl|terrace|tce|trail|circle|highway|hwy|parade|pde|esplanade|esp|grove|gr|square|sq|alley|ally|arcade|arc|parkway|pkwy)";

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

internal readonly record struct AuHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence)
{
    /// <summary>Position, length and classification only: the canonical value is personal data and is never printed.</summary>
    public override string ToString() => $"AuHit {{ Start = {Start}, Length = {Length}, Level = {Level} }}";
}

internal static class AuHits
{
    /// <summary>Drops a later hit that overlaps an earlier one (hits are produced strongest-first), then returns the rest in position order. Linear in the covered length.</summary>
    public static IReadOnlyList<AuHit> Merge(List<AuHit> strongestFirst)
    {
        var kept = new List<AuHit>(strongestFirst.Count);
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
        List<AuHit> hits, Regex pattern, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            if (v.Success && canonical(v.Value) is { } c) hits.Add(new AuHit(v.Index, v.Length, c, level, confidence, evidence));
        }
    }

    private static readonly Regex TrailingGroup = new(@"[ \u00A0\u202F][0-9]{1,2}$", RegexOptions.CultureInvariant, AuPatterns.Timeout);

    private static readonly Regex CountWordAfter = new(@"\G[ \u00A0\u202F]{1,2}" + AuPatterns.CountName, RegexOptions.CultureInvariant, AuPatterns.Timeout);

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
    private static AuHit? Read(Group v, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        string value = v.Value;
        string? whole = canonical(value);
        var tail = TrailingGroup.Match(value);
        if (tail.Success && CountWordAfter.IsMatch(text, v.Index + v.Length))
        {
            string cut = value[..tail.Index];
            if ((whole is null || HasHyphen(cut)) && canonical(cut) is { } c) return new AuHit(v.Index, cut.Length, c, level, confidence, evidence);
        }

        return whole is { } w ? new AuHit(v.Index, v.Length, w, level, confidence, evidence) : null;
    }

    /// <summary>
    /// Like <see cref="Add"/> for a labelled value whose last group may be refused because a day or an hour follows it (<paramref name="pattern"/>, see
    /// <see cref="AuPatterns.MoreDigits"/>). When that refusal leaves a value <paramref name="canonical"/> does not accept (too few digits), the input is ambiguous and is protected,
    /// not cut and not dropped: <paramref name="plain"/> (the same pattern without the refusal) is used for that label only. The two-digit count rule is in <see cref="Read"/>.
    /// </summary>
    public static void AddCutOrWhole(
        List<AuHit> hits, Regex pattern, Regex plain, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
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
    public static void Repeat(List<AuHit> hits, string text, Regex finder, Func<string, string?> canonical, Func<AuHit, bool> identifying)
    {
        Dictionary<string, AuHit>? known = null;
        foreach (var hit in hits)
        {
            if (identifying(hit)) (known ??= new Dictionary<string, AuHit>(StringComparer.Ordinal)).TryAdd(hit.Canonical, hit);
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
/// Tax file number (TFN). The ATO publishes no check rule (it makes the algorithm available on request to registered developers) and no text that could be read states the length
/// or the printed form, so: behind a label (TFN, tax file number / no) eight or nine digits, written together or in groups of three, are Level 3 with no check. Nine digits in groups
/// of three with no label are read only when the (second-hand) TFN check passes and only as a question (Level 1): about one in eleven random groups passes. Nine digits written
/// together with no label are not read. A group right after ABN, ACN, ARBN, ARSN or BSB is not read (a public business or branch identifier). Nine zeros are never asked about.
/// </summary>
public static class AuTfn
{
    // Behind a label the eight-digit number is also read in groups of two, three, three (12 345 678), as well as three, three, two or three (docs/au-pack.md, amendments).
    private const string Grouped = "[0-9]{3}" + AuPatterns.SepLoose + "[0-9]{3}" + AuPatterns.SepLoose + "[0-9]{2,3}|[0-9]{2}" + AuPatterns.SepLoose + "[0-9]{3}" + AuPatterns.SepLoose + "[0-9]{3}";

    private const string LongLabel = @"tax[ ]file[ ](?:number|no\.?|num\.?)";

    // "TFN" is the label of the form; a short label still needs a real separator, except in upper case (see LabelledUpper).
    private const string ShortLabel = "TFN";

    private static readonly Regex LabelledLong = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + LongLabel + AuPatterns.GapOpt + AuPatterns.Start + "(?<v>" + Grouped + "|[0-9]{8,9})" + AuPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShort = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + ShortLabel + AuPatterns.GapReq + AuPatterns.Start + "(?<v>" + Grouped + "|[0-9]{8,9})" + AuPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledUpper = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + ShortLabel + @"[ ]{1,2}" + AuPatterns.Start + "(?<v>" + Grouped + "|[0-9]{8,9})" + AuPatterns.End);

    // Nine digits in groups of three with ONE separator style. Not part of a longer grouped run (an ABN is 2-3-3-3), a path, an address, a currency amount, and not right after the
    // word ABN, ACN, ARBN, ARSN or BSB.
    private static readonly Regex Unlabelled = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_@+#/\\\p{Sc}])(?<!\p{N}[.\-])(?<![0-9]" + AuPatterns.Sep + ")" +
        @"(?<!(?<![\p{L}\p{M}])(?i:abn|acn|arbn|arsn|bsb)[ ]{0,2}[:#.\-]?[ ]{0,2})" +
        @"(?<v>[0-9]{3}(?<s>" + AuPatterns.Sep + ")[0-9]{3}\\k<s>[0-9]{3})" +
        @"(?![\p{L}\p{N}])(?![.\-]\p{N})(?!" + AuPatterns.Sep + "[0-9]{3}(?![0-9]))");

    private static readonly Regex AnyNine = AuPatterns.Make(
        @"(?<![0-9])(?<![0-9]" + AuPatterns.Sep + @")(?=(?<v>[0-9]{3}" + AuPatterns.Sep + "?[0-9]{3}" + AuPatterns.Sep + "?[0-9]{3})(?![0-9]))");

    private static readonly int[] Weights = [1, 4, 3, 7, 5, 8, 6, 9, 10];

    /// <summary>Nine digits that pass the TFN check (the second-hand rule: weights 1, 4, 3, 7, 5, 8, 6, 9, 10, sum divisible by 11; no text that could be read states it).</summary>
    public static bool IsValid(string? nineDigits)
    {
        if (!AuPatterns.AllDigits(nineDigits, 9)) return false;
        int sum = 0;
        for (int i = 0; i < 9; i++) sum += (nineDigits![i] - '0') * Weights[i];
        return sum % 11 == 0;
    }

    private static string? Accepted(string written)
    {
        string digits = AuPatterns.Digits(written);
        return digits.Length is 8 or 9 ? digits : null;
    }

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        AuHits.Add(hits, LabelledLong, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        AuHits.Add(hits, LabelledShort, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        AuHits.Add(hits, LabelledUpper, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        AuHits.Repeat(hits, text, AnyNine, v => AuPatterns.Digits(v) is { Length: 9 } d ? d : null, h => h.Level == RiskLevel.Level3);
        AuHits.Add(hits, Unlabelled, text, v => AuPatterns.Digits(v) is { } d && d != "000000000" && IsValid(d) ? d : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Passport number: no Australian passport number rule could be read (one Home Affairs example is a letter followed by seven digits, and the number is at most nine characters in the
/// machine-readable zone), so it is read only behind a label (passport, Australian passport, passport no / number) as one letter and six to eight digits or two letters and six or
/// seven digits.
/// </summary>
public static class AuPassport
{
    private static readonly Regex Labelled = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:australian[ ]passport|passport)(?:[ ](?:no\.?|number|num\.?))?" + AuPatterns.GapOpt + AuPatterns.Start +
        "(?<v>(?:[A-Za-z][0-9]{6,8}|[A-Za-z]{2}[0-9]{6,7}))" + AuPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        AuHits.Add(hits, Labelled, text, AuPatterns.Compact, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Medicare card number: ten digits (eight card digits, a check digit, an issue number) and an optional individual reference number (IRN) of one digit (Digital Health, Services
/// Australia). Behind a label (Medicare, Medicare card / number / no) ten digits together or in groups of four, five and one, with the IRN after a blank or a slash, are Level 3 with no
/// check. Ten digits in groups of four, five and one with no label, a first digit 2 to 6 and a passing (second-hand) check are read only as a question (Level 1).
/// </summary>
public static class AuMedicare
{
    private const string Value =
        "(?<v>(?:[0-9]{4}" + AuPatterns.Sep + "[0-9]{5}" + AuPatterns.Sep + "[0-9]|[0-9]{10})(?:[ ]?/[ ]?[0-9]|" + AuPatterns.Blank + "(?![0-9]{1,2}" + AuPatterns.Blank + AuPatterns.MonthOrClock + ")[0-9])?)";

    private const string Label = @"medicare(?:[ ](?:card|number|no\.?|num\.?)){0,2}";

    private static readonly Regex Labelled = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Label + AuPatterns.GapOpt + AuPatterns.Start + Value + AuPatterns.End, ignoreCase: true);

    // 4-5-1 with ONE separator style and a first digit 2 to 6. Not part of a longer run, a path, a currency amount.
    private static readonly Regex Unlabelled = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_@+#/\\\p{Sc}])(?<!\p{N}[.\-])(?<![0-9]" + AuPatterns.Sep + ")" +
        @"(?<v>[2-6][0-9]{3}(?<s>" + AuPatterns.Sep + ")[0-9]{5}\\k<s>[0-9])" +
        @"(?![\p{L}\p{N}])(?![.\-]\p{N})(?!" + AuPatterns.Sep + "[0-9]{3}(?![0-9]))");

    private static readonly int[] Weights = [1, 3, 7, 9, 1, 3, 7, 9];

    /// <summary>Ten digits that pass the Medicare check (the second-hand rule: first digit 2 to 6, weights 1, 3, 7, 9, 1, 3, 7, 9 over the first eight digits, the sum modulo 10 is the ninth digit).</summary>
    public static bool IsValid(string? tenDigits)
    {
        if (!AuPatterns.AllDigits(tenDigits, 10) || tenDigits![0] is < '2' or > '6') return false;
        int sum = 0;
        for (int i = 0; i < 8; i++) sum += (tenDigits[i] - '0') * Weights[i];
        return sum % 10 == tenDigits[8] - '0';
    }

    private static string? Accepted(string written)
    {
        string digits = AuPatterns.Digits(written);
        return digits.Length is 10 or 11 ? digits : null;
    }

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        AuHits.Add(hits, Labelled, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        AuHits.Add(hits, Unlabelled, text, v => AuPatterns.Digits(v) is { } d && IsValid(d) ? d : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Driver licence number: no state or territory format could be read in any text, so none is claimed. Behind a label (driver licence / license, driver's licence, licence number, DL)
/// up to two letters and five to ten digits, together or in groups of two to five separated by a space or a hyphen.
/// </summary>
public static class AuDrivingLicence
{
    private static string Value(bool cut) => "(?<v>(?:[A-Za-z]{0,2}-?|(?-i:[A-Z]{1,2})[ ])(?:[0-9]{5,10}|[0-9]{2,5}(?:" + AuPatterns.MoreDigits(2, 5, cut) + "){1,3}))";

    private const string Long =
        @"(?:(?:driver(?:['’]s|s)?|driving)[ ]licen[cs]e(?:[ ](?:card|no\.?|number|num\.?))?|licen[cs]e[ ](?:no\.?|number|num\.?))";

    private static readonly Regex LabelledLong = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Long + AuPatterns.GapOpt + AuPatterns.Start + Value(true) + AuPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledLongWhole = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Long + AuPatterns.GapOpt + AuPatterns.Start + Value(false) + AuPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShort = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:DL|D/L)" + AuPatterns.GapReq + AuPatterns.Start + Value(true) + AuPatterns.End, ignoreCase: true);

    private static readonly Regex LabelledShortWhole = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:DL|D/L)" + AuPatterns.GapReq + AuPatterns.Start + Value(false) + AuPatterns.End, ignoreCase: true);

    private static string? Accepted(string written)
    {
        int digits = AuPatterns.Digits(written).Length;
        return digits is >= 5 and <= 10 ? AuPatterns.Compact(written) : null;
    }

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        AuHits.AddCutOrWhole(hits, LabelledLong, LabelledLongWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        AuHits.AddCutOrWhole(hits, LabelledShort, LabelledShortWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Bank account number: 5 to 20 digits (together, or in up to four groups of 2 to 12) behind an account label. No official length rule could be read. The transit number (five
/// digits), the institution number (three digits) and the nine-digit CACPA routing code are public branch identifiers (Payments Australia) and are NOT read. A date is not an account.
/// </summary>
public static class AuBankAccount
{
    private static string Value(bool cut) => "(?<v>[0-9]{5,20}|[0-9]{2,12}(?:" + AuPatterns.MoreDigits(2, 12, cut) + "){1,3})";

    private static readonly Regex Strong = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:a/c|acct\.?|(?:chequing|checking|cheque|savings|current|bank|deposit)[ ]account|account[ ](?:no|number|num)\b\.?)" + AuPatterns.GapOpt +
        AuPatterns.Start + Value(true) + AuPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex StrongWhole = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:a/c|acct\.?|(?:chequing|checking|cheque|savings|current|bank|deposit)[ ]account|account[ ](?:no|number|num)\b\.?)" + AuPatterns.GapOpt +
        AuPatterns.Start + Value(false) + AuPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex Bare = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])account" + AuPatterns.GapReq + AuPatterns.Start + Value(true) + AuPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex BareWhole = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])account" + AuPatterns.GapReq + AuPatterns.Start + Value(false) + AuPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex DateShape = AuPatterns.Make(@"^(?:19|20)[0-9]{2}" + AuPatterns.Sep + "(?:0[1-9]|1[0-2])" + AuPatterns.Sep + @"(?:0[1-9]|[12][0-9]|3[01])$");

    private static string? Accepted(string written)
    {
        string digits = AuPatterns.Digits(written);
        if (digits.Length is < 5 or > 20) return null;
        return DateShape.IsMatch(written) ? null : digits;
    }

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        AuHits.AddCutOrWhole(hits, Strong, StrongWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        AuHits.AddCutOrWhole(hits, Bare, BareWhole, text, Accepted, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Australian telephone numbers (Telecommunications Numbering Plan 2025: a geographic number is ten digits, a two-digit area code 02, 03, 07 or 08 and an eight-digit local number; a
/// mobile number starts with 04). The national form is written with a leading 0, the international form with +61 and no 0 (the country calling code is second-hand: the plan text that
/// could be read does not state it). Read: mobile `04NN NNN NNN`, geographic `(02) NNNN NNNN` / `02 NNNN NNNN`, and `+61 4NN NNN NNN` / `+61 2 NNNN NNNN`; ten compact digits only with
/// +61 or behind a phone label. Freephone (1800), 13/1300, premium (190) and eight-digit local numbers are not read; neither is a number with another country code.
/// </summary>
public static class AuPhone
{
    private const string National =
        @"(?:04[0-9]{2}(?<a>[ \-.])[0-9]{3}\k<a>[0-9]{3}|0[2378](?<b>[ \-.])[0-9]{4}\k<b>[0-9]{4}|\(0[2378]\)[ ]?[0-9]{4}[ \-.]?[0-9]{4})";

    // Without a label a geographic number is read only with blanks between its groups: `03-1234-5678` is also how a Tokyo number is written.
    private const string NationalUnlabelled =
        @"(?:04[0-9]{2}(?<a>[ \-.])[0-9]{3}\k<a>[0-9]{3}|0[2378][ ][0-9]{4}[ ][0-9]{4}|\(0[2378]\)[ ]?[0-9]{4}[ \-.]?[0-9]{4})";

    private const string International =
        @"(?:\+61[ \-.]?(?:\(0\)[ \-.]?)?(?:4[0-9]{2}(?<c>[ \-.]?)[0-9]{3}\k<c>[0-9]{3}|[2378](?<d>[ \-.]?)[0-9]{4}\k<d>[0-9]{4}))";

    private const string Compact = @"(?:04[0-9]{8}|0[2378][0-9]{8})";

    // Left boundary: not glued into a longer digit / hyphen / dot / plus run (a number is also not the tail of a word), and not the tail of another country code.
    private static readonly Regex Unlabelled = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_+.\-])(?<!\+[0-9]{1,3}[ \-.]?)(?<v>" + International + "|" + NationalUnlabelled + ")" + @"(?![\p{L}\p{N}])(?![.\-]\p{N})");

    private const string Label =
        @"(?:mobile|mob|phone|ph|tel|telephone|cell|fax|contact|whatsapp|call)(?:[ ](?:no|number|num)\.?)?\.?";

    private static readonly Regex Labelled = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])" + Label + AuPatterns.GapOpt + @"(?<![\p{N}])(?<v>" + International + "|" + National + "|" + Compact + ")" + @"(?![\p{L}\p{N}])(?![.\-]\p{N})",
        ignoreCase: true);

    // The nine digits that follow the 0 (or +61) of the number.
    internal static string? Canonical(string written)
    {
        string digits = AuPatterns.Digits(written.Replace("(0)", string.Empty, StringComparison.Ordinal));
        if (digits.Length == 11 && digits.StartsWith("61", StringComparison.Ordinal)) digits = "0" + digits[2..];
        if (digits.Length != 10 || digits[0] != '0') return null;
        return digits[1] switch
        {
            '4' or '2' or '3' or '7' or '8' => "+61" + digits[1..],
            _ => null,
        };
    }

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        AuHits.Add(hits, Labelled, text, Canonical, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC);
        AuHits.Add(hits, Unlabelled, text, Canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Address on one line or a few: a start (a street number with an optional unit prefix such as `Unit 2, 17`, `2/17` or `Level 7 17`, or a postal delivery type: PO Box, GPO Box, Locked Bag
/// ...), up to ten words or parts separated by spaces, commas, hyphens or a line break, and a VALID state and postcode (Australia Post: the abbreviation ACT, NSW, NT, QLD, SA, TAS, VIC or WA,
/// one or two blanks, four digits that belong to that state). The span runs from the start to the end of the postcode; without a valid pair there is no address. A postcode alone behind the
/// word postcode, and a state and postcode in upper case, are read only as a question (Level 1). No postal, suburb or street database is embedded; the locality is an ordinary word.
/// </summary>
public static class AuAddress
{
    private const string State = "(?:ACT|NSW|NT|QLD|SA|TAS|VIC|WA)";

    // A street number (also "5-123", "2/17", "12A") with an optional unit prefix ("Apt 5 - ", "Unit 2, ", "Level 7 "); a postal delivery type (PO Box, GPO Box, Locked Bag ...).
    private const string Civic = @"[0-9]{1,6}[A-Za-z]?(?:[ ]?[\-–/][ ]?[0-9]{1,6}[A-Za-z]?)?";

    // A number written after the word order, invoice, reference, ticket, quantity or page is not a civic number, unless a capital word follows it (Order 12 Main St: ambiguous, protected).
    private const string NumberLabelBefore =
        @"(?:(?<!(?<![\p{L}\p{M}])(?i:order|invoice|ref|reference|ticket|qty|quantity|page)[ ]{1,2}#?)|(?=[0-9]{1,6}[A-Za-z]?[ ]{1,2}\p{Lu}))";

    private static readonly Regex Start = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_\p{Sc}#/\\])(?<!\p{N}[:.,\-])" + NumberLabelBefore + "(?:" +
        @"(?:(?:(?i:apt|apartment|app|appt|suite|ste|unit|level|lvl|floor|fl|flat|shop|office|room|rm|villa|lot)\.?[ ]?#?|#)[A-Za-z0-9]{1,5}(?:[ ]{0,2}[\-–,][ ]{0,2}|[ ]{1,2}))?" + Civic + @"(?=[ ]{1,2}\p{L}|,[ ]{0,2}\p{L}|[ ]{1,2}[0-9]{1,6}[ ]{1,2}\p{L})" +
        @"|(?i:p\.?[ ]?o\.?[ ]?box|gpo[ ]box|locked[ ]bag|private[ ]bag|care[ ]po|cmb|cma|cpa|rmb|rms|rsd)[ ]{0,2}[0-9]{1,6}[A-Za-z]?(?![\p{L}\p{N}]))");

    private static readonly Regex PostalTail = AuPatterns.Make(
        @"\G(?:[ ]{0,2},?[ ]{0,2}(?:\r?\n[ \t]{0,6})?|[ ]{0,2}[\-–][ ]{0,2})(?<p>(?<st>(?i:" + State + @"))[ ]{1,2}(?<pc>[0-9]{4}))(?![\p{L}\p{N}])(?![.\-]\p{N})");

    // A word of the address: letters (accents allowed), digits, a few joiners; a full stop only after an abbreviation of one to four letters ("St.", "Ave.", "boul.").
    private static readonly Regex Part = AuPatterns.Make(
        @"\G(?:[ ]{1,2}|[ ]{0,2},[ ]{0,2}(?:\r?\n[ \t]{0,6})?|[ ]{0,2}\r?\n[ \t]{0,6}|[ ]{0,2}[\-–][ ]{0,2})" +
        @"(?<w>\(?[\p{L}\p{N}][\p{L}\p{M}\p{N}'’#&/\-]{0,30}\)?(?:(?<=(?<!\p{L})\p{L}{1,4})\.)?)");

    private static readonly Regex LabelledPostal = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?:postal[ ]code|post[ ]code|postcode)" + AuPatterns.GapOpt + AuPatterns.Start + "(?<v>[0-9]{4})" + AuPatterns.End, ignoreCase: true);

    // The state in upper case and its postcode, as Australia Post prints them. Not a part of a longer token, a path, a file name.
    private static readonly Regex UpperStatePostcode = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_#/\\.\-@])(?<v>" + State + @"[ ]{1,2}[0-9]{4})(?![\p{L}\p{N}])(?![.\-]\p{N})");

    private static bool In(int n, int lo, int hi) => n >= lo && n <= hi;

    /// <summary>True when the four-digit postcode belongs to the state or territory (Australia Post ranges, 2017; not a current official list).</summary>
    internal static bool PostcodeFits(string state, string postcode)
    {
        if (postcode.Length != 4 || !int.TryParse(postcode, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int pc)) return false;
        return state.ToUpperInvariant() switch
        {
            "NSW" => In(pc, 1000, 2599) || In(pc, 2620, 2899) || In(pc, 2921, 2999),
            "VIC" => In(pc, 3000, 3999) || In(pc, 8000, 8999),
            "QLD" => In(pc, 4000, 4999) || In(pc, 9000, 9999),
            "SA" => In(pc, 5000, 5999),
            "WA" => In(pc, 6000, 6999),
            "TAS" => In(pc, 7000, 7999),
            "ACT" => In(pc, 200, 299) || In(pc, 2600, 2619) || In(pc, 2900, 2920),
            "NT" => In(pc, 800, 999),
            _ => false,
        };
    }

    private static bool PostcodeFitsAnyState(string postcode) =>
        PostcodeFits("NSW", postcode) || PostcodeFits("VIC", postcode) || PostcodeFits("QLD", postcode) || PostcodeFits("SA", postcode) || PostcodeFits("WA", postcode) ||
        PostcodeFits("TAS", postcode) || PostcodeFits("ACT", postcode) || PostcodeFits("NT", postcode);


    private const int MaxParts = 10;

    // What follows a would-be civic number: a month name (the number is a day, 1 to 31), or a count or unit word or a.m./p.m. (the number is a count or a time). That reading holds
    // unless the next word makes it a street: a capital word (March Road, 5 Items Lane) or a street-type word (5 may street). A street phrase closed by a comma, a semicolon or a line
    // break stays an address. When it is not closed ("12 March street fair at 123 Main St") and another civic number of its own (not a unit) starts an address before the same postal
    // code, the first number is the date or count. A day number above 31 and a number glued to anything else are not read as dates.
    private const string StreetTail =
        @"(?<street>[ ]{1,2}(?:\p{Lu}[\p{L}\p{M}'’\-]*|" + "StreetTypeName" + @")(?<closed>[ ]{0,2}(?:[,;]|\r?\n|\z))?)?";

    private static readonly Regex MonthAfter = AuPatterns.Make(@"\G[ ]{1,2}" + AuPatterns.MonthName + StreetTail.Replace("StreetTypeName", AuPatterns.StreetTypeName));

    private static readonly Regex CountAfter = AuPatterns.Make(@"\G[ ]{1,2}" + AuPatterns.CountOrClock + StreetTail.Replace("StreetTypeName", AuPatterns.StreetTypeName));

    private static readonly Regex LastNumber = AuPatterns.Make(@"[0-9]{1,6}$");

    // A number written after one of these words is a unit or a box, not the civic number of another address.
    private static readonly Regex UnitLabelBefore = AuPatterns.Make(@"(?:(?<![\p{L}\p{M}])(?i:apt|apartment|app|appt|suite|ste|unit|level|lvl|floor|fl|flat|shop|office|villa|lot|bldg|building|room|rm|no|hwy|highway)\.?[ ]?#?|#)$");

    // A later start that is a box, a rural route or general delivery is not the civic number of another address.
    private static readonly Regex BoxStart = AuPatterns.Make(@"^(?i:p\.?[ ]?o\.?[ ]?box|gpo[ ]box|locked[ ]bag|private[ ]bag|care[ ]po|cmb|cma|cpa|rmb|rms|rsd)");

    // A word of a sentence (a word that starts in lower case) between the word that made the number a street and the later start: "street fair at 123 Main St".
    // Words that belong to a street name are not sentence words: "of" and "the", directions and the street-type words.
    private static readonly Regex SentenceWord = AuPatterns.Make(
        @"(?<![\p{L}\p{M}])(?!(?i:(?:of|the|north|south|east|west|n|s|e|w)(?![\p{L}\p{M}]))|" +
        AuPatterns.StreetTypeName + @")\p{Ll}[\p{L}\p{M}]*");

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

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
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
                if (tail.Success && PostcodeFits(tail.Groups["st"].Value, tail.Groups["pc"].Value))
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
            hits.Add(new AuHit(m.Index, end - m.Index, text.Substring(m.Index, end - m.Index).ToUpperInvariant(), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        AuHits.Add(hits, LabelledPostal, text, v => PostcodeFitsAnyState(v) ? v : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.SC);
        AuHits.Add(hits, UpperStatePostcode, text, v => PostcodeFits(v[..v.IndexOf(' ')], v[(v.LastIndexOf(' ') + 1)..]) ? AuPatterns.Compact(v) : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);
        return AuHits.Merge(hits);
    }
}

/// <summary>
/// Name next to an English label with a real separator, or after an honorific. Labels that name a person's name (full / first / last / given / family / maiden name,
/// surname, "name of applicant" ...) are Level 2; role words (applicant, customer, patient ...) need at least two words; a bare "name" and honorifics are only a question (Level 1).
/// A name may carry accents, hyphens, apostrophes and the lower-case particles de, du, des, de la, la, le, van, von, di, da. A name ends before the label of the next field.
/// Names without a label or an honorific, and names in other scripts, are not read.
/// </summary>
public static class AuName
{
    // A name token never ends inside an identifier that goes on with letters and a digit; the look-ahead is bounded (30 characters) so that a long run of capitals stays linear.
    // A full stop is part of a token inside it (J.R.) or after a one- or two-letter abbreviation (J., Jr., Dr., St.). After a longer word it ends the sentence, not the name.
    private const string Token = @"(?:d['’])?\p{Lu}(?:[\p{L}\p{M}'’\-]|\.(?=\p{L})){0,24}(?:(?<=(?<![\p{L}\p{M}])(?:(?:\p{L}\p{M}*){1,2}|(?i:Mohd|Moh|Smt|Geo|Chas|Thos|Jas|Robt|Benj|Jno|Ste|Mme|Mlle|Mrs|Prof)))\.)?(?![\p{L}\p{M}]{0,30}\p{N})";

    private const string Tokens = Token + "(?:[  ](?:" + GlobalNameParticles.Alternation + "[ ])?" + Token + "){0,4}";

    private static readonly Regex Specific = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:full[ ]name|first[ ]name|last[ ]name|middle[ ]name|given[ ]names?|family[ ]name|legal[ ]name|maiden[ ]name|surname|" +
        @"(?:applicant|customer|client|patient|employee|beneficiary|member|cardholder|account[ ]holder|holder)(?:'s|’s)?[ ]name|" +
        @"name[ ]of[ ](?:the[ ])?(?:applicant|customer|client|account[ ]holder|cardholder|patient|beneficiary|employee|member))" +
        AuPatterns.GapReq + "(?<v>" + Tokens + ")");

    // COMMON-WP01 D1: a SURNAME that begins with a lower-case particle ("Surname: van der Berg"): the label names a surname, the first word is a particle and a capitalised word follows.
    private static readonly Regex SurnameLed = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:last[ ]name|family[ ]name|surname)" + AuPatterns.GapReq + "(?<v>(?:" + GlobalNameParticles.Alternation + "[ ])+" + Tokens + ")");

    private static readonly Regex Role = AuPatterns.Make(
        @"(?<![\p{L}\p{N}_])(?i:applicant|customer|client|patient|beneficiary|cardholder)" + AuPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Generic = AuPatterns.Make(@"(?<![\p{L}\p{N}_])(?i:name)" + AuPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Honorific = AuPatterns.Make(@"(?<![\p{L}\p{N}.])(?:Mr|Mrs|Ms|Miss|Mx|Dr|Prof)\.?[ ](?<v>" + Tokens + ")");

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "TFN", "Tax", "Medicare", "Passport", "Phone", "Tel", "Telephone", "Cell", "Mobile", "Fax", "Contact", "WhatsApp", "Email", "E-mail", "Address", "DOB", "Date", "Account", "BSB",
        "ABN", "ACN", "Licence", "License", "Postcode", "Postal", "Code", "State", "Street", "Name", "DL", "Customer", "Client", "Applicant", "Patient", "Card",
    };

    private static void Add(List<AuHit> hits, Regex pattern, string text, int minimumWords, RiskLevel level, bool led = false)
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
            hits.Add(new AuHit(v.Index, end, value[..end], level, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }
    }

    internal static IReadOnlyList<AuHit> Scan(string text)
    {
        var hits = new List<AuHit>();
        Add(hits, Specific, text, 1, RiskLevel.Level2);
        Add(hits, Role, text, 2, RiskLevel.Level2);
        Add(hits, SurnameLed, text, 1, RiskLevel.Level2, led: true);
        Add(hits, Generic, text, 1, RiskLevel.Level1);       // Level 1 + Medium = the user is asked (Low would be a Bypass)
        Add(hits, Honorific, text, 1, RiskLevel.Level1);
        return AuHits.Merge(hits);
    }
}
