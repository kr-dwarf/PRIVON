using System.Text;
using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;

namespace Privon.BrProductIntegration;

// PRIVON 0.4.3 (BR-WP01) -- the Brazil detection cores. Pure functions over the RAW text that return spans in raw UTF-16 coordinates (this pack folds nothing). Nothing here
// reads settings, storage, the clock or the network, and no third-party data set is embedded.
//
// DESIGN RULES (enforced by tests):
//   * A digit run is never a Brazilian identifier because of its length. Without a label only shapes that carry their own evidence are read: the punctuated CPF and CNPJ
//     masks with valid check digits, a "+55" or "(DD)" or "DD NNNNN-NNNN" phone number, a street address and a Pix "copia e cola" payload. One exception (Controller,
//     2026-12-15): eleven digits written together that pass the CPF check digits are asked about (Level 1), never rewritten on that evidence alone.
//   * Check digits are applied only where an official document states the algorithm (CPF, CNPJ, CNS, PIS/PASEP). CNH, RG, passport and account numbers have none.
//   * Every pattern is bounded and the matching is linear. An exception (a match timeout) is never caught: a scan that failed must not look like "nothing found".
//
// OFFICIAL BASIS AND ITS LIMITS: docs/br-pack.md.
internal static class BrPatterns
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>One blank inside a number: a space, a no-break space or a narrow no-break space.</summary>
    public const string Blank = @"[ \u00A0\u202F]";

    /// <summary>One hyphen-like character: ASCII hyphen, U+2010..2015, minus sign U+2212.</summary>
    public const string Hy = @"[\-\u2010-\u2015\u2212]";

    public const string Dot = @"(?:\.|" + Blank + ")";

    public const string Dash = "(?:" + Hy + "|" + Blank + ")";

    /// <summary>A value starts here: nothing alphanumeric before it, and it is not joined to earlier digits by a dot or a hyphen (the tail of a longer number).
    /// A slash or a comma separates values ("111.444.777-35/529.982.247-25"), so it does not block.</summary>
    public const string Start = @"(?<![\p{L}\p{N}])(?<!\p{N}[.\-])";

    /// <summary>A value ends here: nothing alphanumeric after it, and no further digits joined by a dot or a hyphen.</summary>
    public const string End = @"(?![\p{L}\p{N}])(?![.\-]\p{N})";

    private const string Line = @"(?:\r?\n[ \t|]{0,6})?";

    private const string Separator = @"(?:[:=#|,]|" + Hy + @"|é|e\u0301|is(?=[ \t\u00A0]))";

    /// <summary>"nº", "n°", "no.", "número", "number" written between a label and its value.</summary>
    private const string NumberWord = @"(?:[ \u00A0]{0,3}(?:n[º°]\.?|n\.[º°]|no\.|num\.|n(?:ú|u\u0301?)mero|number|num))?";

    /// <summary>Whose identifier it is, written between an identifier's label and its value: "CPF do cliente", "RG (titular)". Never applied to name labels.</summary>
    public const string Qualifier =
        @"(?:(?:[ ]d(?:[aoe]s?)[ ]\p{L}{2,20}|[ ]{0,2}\((?=[^()\r\n]{0,29}\p{L})[^()\r\n]{1,30}\))(?=[ \t ]{0,3}(?:[:=]|é[ ]|é[ ])))?";

    /// <summary>The only qualifiers the bare word "conta" may carry: who holds the account ("conta de luz: 150" is a bill, not an account).</summary>
    public const string HolderQualifier =
        @"(?:[ ]d[oa][ ](?:titular|cliente|favorecid[oa]|benefici(?:á|á?)ri[oa]|recebedor|pagador)|[ ]{0,2}\((?:titular|cliente|favorecid[oa])\))?";

    /// <summary>After an identifier label that needs no separator: a qualifier, blanks, at most one separator, at most ONE line break. All bounded.</summary>
    public const string GapOpt = Qualifier + NumberWord + @"(?:[ \t\u00A0]{0,6}" + Separator + @")?[ \t\u00A0]{0,6}" + Line;

    /// <summary>After a SHORT or common-word label: a real separator, "nº", a tab or a line break is required; a blank alone is not enough.</summary>
    public const string GapReq =
        @"(?:" + NumberWord + @"[ \t\u00A0]{0,6}" + Separator + @"[ \t\u00A0]{0,6}" + Line +
        @"|[ \u00A0]{0,3}(?:n[º°]\.?|n\.[º°])[ \t\u00A0]{0,6}" + Line + @"|[ ]{0,6}\t[ \t]{0,6}" + Line + @"|[ \t]{0,6}\r?\n[ \t|]{0,6})";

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

    public static bool AllSame(string s)
    {
        foreach (char c in s)
        {
            if (c != s[0]) return false;
        }

        return true;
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

internal readonly record struct BrHit(
    int Start, int Length, string Canonical, RiskLevel Level, DetectionConfidence Confidence, ResolutionEvidence Evidence)
{
    /// <summary>Position, length and classification only: the canonical value is personal data and is never printed.</summary>
    public override string ToString() => $"BrHit {{ Start = {Start}, Length = {Length}, Level = {Level} }}";
}

/// <summary>Drops a later hit that overlaps an earlier one (hits are produced strongest-first), then returns the rest in position order.</summary>
internal static class BrHits
{
    public static IReadOnlyList<BrHit> Merge(List<BrHit> strongestFirst)
    {
        var kept = new List<BrHit>(strongestFirst.Count);
        int last = 0;
        foreach (var hit in strongestFirst) last = Math.Max(last, hit.Start + hit.Length);
        var taken = new System.Collections.BitArray(last);      // positions already covered: linear in the total length of the hits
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

    // Every place where eleven digits stand, written together or in CPF / PIS groups; only a longer digit run blocks.
    private static readonly Regex ElevenDigits = BrPatterns.Make(@"(?<![0-9])(?=(?<v>[0-9]{3}[. ]?[0-9]{3}[. ]?[0-9]{3}[\-./ ]?[0-9]{2})(?![0-9]))");

    /// <summary>
    /// A value this text has already identified is the same value wherever else its digits stand -- also in a file name, a path or a reference, where the boundaries that
    /// protect an UNKNOWN number would leave it. Adds a copy of the identifying hit (same level, same canonical, so the same placeholder) for each such place. Eleven-digit
    /// values only: they are the ones a bare CPF can be confused with. Call after the identifying hits and before any weaker reading.
    /// </summary>
    public static void Repeat(List<BrHit> hits, string text, Func<BrHit, string> digitsOf)
    {
        Dictionary<string, BrHit>? known = null;
        foreach (var hit in hits)
        {
            string key = digitsOf(hit);
            if (BrPatterns.AllDigits(key, 11)) (known ??= new Dictionary<string, BrHit>(StringComparer.Ordinal)).TryAdd(key, hit);
        }

        if (known is null) return;
        foreach (Match m in ElevenDigits.Matches(text))
        {
            var v = m.Groups["v"];
            if (!known.TryGetValue(BrPatterns.Digits(v.Value), out var source)) continue;
            // The copy keeps the level of the value it repeats (also inside an e-mail address: the Level 3 candidate then covers the whole address, see BrCandidateDetectorBase).
            hits.Add(source with { Start = v.Index, Length = v.Length });
        }
    }

    /// <summary>Adds one hit for every match of <paramref name="pattern"/> whose "v" group <paramref name="canonical"/> accepts (returns non-null).</summary>
    public static void Add(
        List<BrHit> hits, Regex pattern, string text, Func<string, string?> canonical, RiskLevel level, DetectionConfidence confidence, ResolutionEvidence evidence)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            if (v.Success && canonical(v.Value) is { } c) hits.Add(new BrHit(v.Index, v.Length, c, level, confidence, evidence));
        }
    }
}

/// <summary>
/// CPF: 11 digits, the last two check digits (modulus 11; a remainder below 2 gives 0), and a number of one repeated digit is refused (ANS, SIB "Algoritmos Aplicativo de
/// carga", gov.br). The Carteira de Identidade Nacional carries the CPF number (Governo Digital), so its labels read it too. Without a label the punctuated mask
/// NNN.NNN.NNN-NN is read, and eleven digits written together with valid check digits are read as a question (Level 1): about one in a hundred random eleven-digit
/// numbers passes. That run must stand alone: it is not read inside a longer token, a path, a URL query, an e-mail address or a file name, after a currency sign, before a
/// decimal part or a percent sign. A value that also appears with a label or the mask in the same text is the same CPF and takes that level, so it is not asked twice.
/// </summary>
public static class BrCpf
{
    private const string Value =
        "[0-9]{3}" + BrPatterns.Dot + "?[0-9]{3}" + BrPatterns.Dot + "?[0-9]{3}(?:" + BrPatterns.Dash + @"|[./])?[0-9]{2}";

    private const string Label =
        @"(?:CPF(?:[ ]?/[ ]?(?:MF|CNPJ))?|CNPJ[ ]?/[ ]?CPF|C\.P\.F\.?|cadastro[ ]de[ ]pessoas?[ ]f(?:í|i\u0301?)sicas?|CIN|carteira[ ]de[ ]identidade[ ]nacional|(?:chave[ ])?pix)";

    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])" + Label + BrPatterns.GapOpt + BrPatterns.Start + "(?<v>" + Value + ")" + BrPatterns.End, ignoreCase: true);

    private static readonly Regex Mask = BrPatterns.Make(
        BrPatterns.Start + @"(?<v>[0-9]{3}\.[0-9]{3}\.[0-9]{3}" + BrPatterns.Hy + "[0-9]{2})" + BrPatterns.End);

    // Eleven digits standing alone. Each look-around is a structural boundary: a longer token (letters, digits, underscore, or a dot / hyphen / slash join), a path, an
    // e-mail address, "+" (a phone number), "#" (a reference), "-" (a negative number), a currency amount, a URL query value, a decimal or a percentage. Commas,
    // semicolons, blanks, tabs and line breaks separate list items and do not block; "1,11144477735" inside a line with nothing listed after it is read as a decimal number; at the start of a line it is a CSV row.
    private static readonly Regex Bare = BrPatterns.Make(
        @"(?<![\p{L}\p{N}_@+#/\\\-\p{Sc}])(?<![\p{L}\p{N}]\.)(?<!\p{Sc}[  ]{1,3})(?<![?&][\p{L}\p{N}_\-]{1,40}=)" +
        "(?<v>[0-9]{11})" +
        @"(?!(?<=(?<![0-9])(?<!^)(?<![\r\n])[0-9]{1,3},[0-9]{11})(?![,;|\t]))" +
        @"(?![\p{L}\p{N}_])(?![.\-/\\@_][\p{L}\p{N}])(?!,[0-9]{1,2}(?![0-9]|,[\p{L}\p{N}]))(?![  ]{0,2}%)");

    public static bool IsValid(string? elevenDigits)
    {
        if (!BrPatterns.AllDigits(elevenDigits, 11) || BrPatterns.AllSame(elevenDigits!)) return false;
        int first = 0, second = 0;
        for (int i = 0; i < 9; i++)
        {
            int d = elevenDigits![i] - '0';
            first += d * (10 - i);
            second += d * (11 - i);
        }

        int check1 = Check(first);
        int check2 = Check(second + 2 * check1);
        return elevenDigits![9] - '0' == check1 && elevenDigits[10] - '0' == check2;
    }

    private static int Check(int sum) => sum % 11 < 2 ? 0 : 11 - sum % 11;

    private static string? Canonical(string written)
    {
        string digits = BrPatterns.Digits(written);
        return IsValid(digits) ? digits : null;
    }

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, Labelled, text, Canonical, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        BrHits.Add(hits, Mask, text, Canonical, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.S);

        // A value identified above is that CPF wherever it stands again: it takes the same level and is not asked about.
        BrHits.Repeat(hits, text, h => h.Canonical);
        BrHits.Add(hits, Bare, text, v => IsValid(v) ? v : null, RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.S);     // Level 1 + Medium = the user is asked

        return BrHits.Merge(hits);
    }
}

/// <summary>
/// CNPJ, numeric and alphanumeric (Receita Federal, "CNPJ Alfanumérico - Perguntas e Respostas"): 12 positions 0-9 or A-Z followed by two numeric check digits, mask
/// XX.XXX.XXX/XXXX-DV; each character is worth its ASCII code minus 48 and the check digits are modulus 11 with weights 2..9 from the right (a remainder below 2 gives 0).
/// Numeric numbers stay valid. Without a label only the punctuated mask with capital letters is read.
/// </summary>
public static class BrCnpj
{
    private const string Value =
        "[A-Z0-9]{2}" + BrPatterns.Dot + "?[A-Z0-9]{3}" + BrPatterns.Dot + "?[A-Z0-9]{3}(?:/|" + BrPatterns.Blank + ")?[A-Z0-9]{4}" + BrPatterns.Dash + "?[0-9]{2}";

    private const string Label =
        @"(?:CNPJ(?:[ ]?/[ ]?(?:MF|CPF))?|CPF[ ]?/[ ]?CNPJ|C\.N\.P\.J\.?|cadastro[ ]nacional[ ]d[ae][ ]pessoas?[ ]jur(?:í|i\u0301?)dicas?|(?:chave[ ])?pix)";

    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])" + Label + BrPatterns.GapOpt + BrPatterns.Start + "(?<v>" + Value + ")" + BrPatterns.End, ignoreCase: true);

    private static readonly Regex Mask = BrPatterns.Make(
        BrPatterns.Start + @"(?<v>[A-Z0-9]{2}\.[A-Z0-9]{3}\.[A-Z0-9]{3}/[A-Z0-9]{4}" + BrPatterns.Hy + "[0-9]{2})" + BrPatterns.End);

    private static readonly int[] Weights = [6, 5, 4, 3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    public static bool IsValid(string? fourteen)
    {
        if (fourteen is null || fourteen.Length != 14 || BrPatterns.AllSame(fourteen)) return false;
        for (int i = 0; i < 14; i++)
        {
            char c = fourteen[i];
            bool ok = (c >= '0' && c <= '9') || (i < 12 && c >= 'A' && c <= 'Z');
            if (!ok) return false;
        }

        return fourteen[12] - '0' == Check(fourteen, 12) && fourteen[13] - '0' == Check(fourteen, 13);
    }

    private static int Check(string value, int count)
    {
        int sum = 0;
        for (int i = 0; i < count; i++) sum += (value[i] - 48) * Weights[Weights.Length - count + i];
        return sum % 11 < 2 ? 0 : 11 - sum % 11;
    }

    private static string? Canonical(string written)
    {
        string compact = BrPatterns.Compact(written);
        return IsValid(compact) ? compact : null;
    }

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, Labelled, text, Canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.SC);
        BrHits.Add(hits, Mask, text, Canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// Cartão Nacional de Saúde: 15 digits, checked exactly as the ANS SIB algorithm document states (a "definitive" number derived from an 11-digit base, or a "provisional"
/// number whose weighted sum, weights 15..1, divides by 11). A label is required.
/// </summary>
public static class BrCns
{
    private const string Sep = "(?:" + BrPatterns.Blank + @"|[.\-])";

    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:CNS|cart(?:ã|a\u0303?)o[ ](?:nacional[ ]de[ ]sa(?:ú|u\u0301?)de|(?:do[ ])?SUS)|SUS)" + BrPatterns.GapOpt + BrPatterns.Start +
        "(?<v>[0-9]{3}" + Sep + "?[0-9]{4}" + Sep + "?[0-9]{4}" + Sep + "?[0-9]{4})" + BrPatterns.End, ignoreCase: true);

    public static bool IsValid(string? fifteenDigits)
    {
        if (!BrPatterns.AllDigits(fifteenDigits, 15) || BrPatterns.AllSame(fifteenDigits!)) return false;
        string s = fifteenDigits!;

        int all = 0;
        for (int i = 0; i < 15; i++) all += (s[i] - '0') * (15 - i);
        if (all % 11 == 0) return true;   // provisional rule

        int sum = 0;
        for (int i = 0; i < 11; i++) sum += (s[i] - '0') * (15 - i);
        int check = 11 - sum % 11;
        if (check == 11) check = 0;
        string middle = "000";
        if (check == 10)
        {
            check = 11 - (sum + 2) % 11;
            middle = "001";
        }

        return string.Equals(s, string.Concat(s.AsSpan(0, 11), middle, check.ToString(System.Globalization.CultureInfo.InvariantCulture)), StringComparison.Ordinal);
    }

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, Labelled, text, v => BrPatterns.Digits(v) is var d && IsValid(d) ? d : null, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return BrHits.Merge(hits);
    }
}

/// <summary>PIS / PASEP / NIS / NIT: 11 digits, the last a modulus-11 check digit with weights 3,2,9,8,7,6,5,4,3,2 (10 or 11 becomes 0; ANS SIB algorithm document). A label is required.</summary>
public static class BrPis
{
    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:PIS(?:[ ]?/[ ]?PASEP)?|PASEP|NIS|NIT|n(?:ú|u\u0301?)mero[ ]de[ ]identifica(?:ç|c\u0327?)(?:ã|a\u0303?)o[ ](?:social|do[ ]trabalhador))" +
        BrPatterns.GapOpt + BrPatterns.Start +
        "(?<v>[0-9]{3}" + BrPatterns.Dot + "?[0-9]{5}" + BrPatterns.Dot + "?[0-9]{2}" + BrPatterns.Dash + "?[0-9])" + BrPatterns.End, ignoreCase: true);

    private static readonly int[] Weights = [3, 2, 9, 8, 7, 6, 5, 4, 3, 2];

    public static bool IsValid(string? elevenDigits)
    {
        if (!BrPatterns.AllDigits(elevenDigits, 11) || BrPatterns.AllSame(elevenDigits!)) return false;
        int sum = 0;
        for (int i = 0; i < 10; i++) sum += (elevenDigits![i] - '0') * Weights[i];
        int check = 11 - sum % 11;
        if (check >= 10) check = 0;
        return elevenDigits![10] - '0' == check;
    }

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, Labelled, text, v => BrPatterns.Digits(v) is var d && IsValid(d) ? d : null, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        BrHits.Repeat(hits, text, h => h.Canonical);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// CNH national registration number: 9 characters plus 2 check digits (CONTRAN Resolução 886/2021, art. 4 I). The check-digit algorithm is not published there, so none is
/// applied. A label is required; the value is 11 digits written together.
/// </summary>
public static class BrCnh
{
    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:CNH|carteira[ ](?:nacional[ ])?de[ ]habilita(?:ç|c\u0327?)(?:ã|a\u0303?)o|carteira[ ]de[ ]motorista)(?:[ ]registro)?" + BrPatterns.GapOpt +
        BrPatterns.Start + "(?<v>[0-9]{11})" + BrPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, Labelled, text, v => BrPatterns.AllSame(v) ? null : v, RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.SC);
        BrHits.Repeat(hits, text, h => h.Canonical);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// The older Registro Geral: issued by each state, with no national format or check rule found in an official source. So it is read only next to a label, as 5 to 11 digits
/// (optionally grouped with dots, with a state prefix such as "MG-" and a final digit or X after a hyphen). The new identity card carries the CPF and is read by
/// <see cref="BrCpf"/>.
/// </summary>
public static class BrRg
{
    private const string Value = "(?:[A-Z]{2}" + BrPatterns.Dash + @"?)?(?:[0-9]{11}|[0-9]{1,3}(?:\.?[0-9]{3}){1,2}(?:" + BrPatterns.Hy + "?[0-9X])?)";

    private const string Long = @"(?:registro[ ]geral|carteira[ ]de[ ]identidade|identidade)";

    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:" + Long + BrPatterns.GapOpt + @"|(?:RG|R\.G\.)" + BrPatterns.Qualifier + BrPatterns.GapReq + @"|(?:RG|R\.G\.)[ ]{1,3}(?=(?:[A-Z]{2}-?)?[0-9]{1,3}\.[0-9]{3})|(?-i:RG)[ ]{1,3}(?=[0-9]{7,11}(?![0-9])))" +
        BrPatterns.Start + "(?<v>" + Value + ")" + BrPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(
            hits, Labelled, text,
            v => BrPatterns.Digits(v).Length is >= 5 and <= 11 ? BrPatterns.Compact(v) : null,
            RiskLevel.Level3, DetectionConfidence.Medium, ResolutionEvidence.S);
        BrHits.Repeat(hits, text, h => h.Canonical);
        return BrHits.Merge(hits);
    }
}

/// <summary>Brazilian passport: two letters (the "série") and six digits, for example CS265436 (Polícia Federal). No check digit is documented. A label is required.</summary>
public static class BrPassport
{
    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:passaporte|passport)(?:[ ](?:brasileiro|brazilian))?(?:[ ](?:number|no\.?|#))?" + BrPatterns.GapOpt + BrPatterns.Start +
        "(?<v>[A-Z]{2}" + BrPatterns.Blank + "?[0-9]{6})" + BrPatterns.End, ignoreCase: true);

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, Labelled, text, BrPatterns.Compact, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// Pix (Banco Central). A CPF, CNPJ, phone or e-mail used as a key is read by the detector of that kind. This one reads what is specific to Pix: a random key (EVP, a UUID;
/// DICT manual) next to a Pix label, and a "Pix copia e cola" BR Code payload (starts "000201", carries the GUI "br.gov.bcb.pix", ends with "6304" and four hex digits),
/// which holds the key and the receiver's name. A UUID without a Pix label is not read.
/// </summary>
public static class BrPix
{
    private static readonly Regex Evp = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:chave[ ](?:pix[ ]aleat(?:ó|o\u0301?)ria|aleat(?:ó|o\u0301?)ria(?:[ ]pix)?|pix|evp)|pix(?:[ ](?:aleat(?:ó|o\u0301?)rio|evp))?|EVP)" + BrPatterns.GapOpt +
        BrPatterns.Start + "(?<v>[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})" + @"(?![\p{L}\p{N}\-])", ignoreCase: true);

    private static readonly Regex Crc = BrPatterns.Make("6304[0-9A-Fa-f]{4}" + @"(?![\p{L}\p{N}])");

    private const string Gui = "br.gov.bcb.pix";

    private const int MaxPayload = 512;

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        for (int at = text.IndexOf("000201", StringComparison.Ordinal); at >= 0; at = text.IndexOf("000201", at + 1, StringComparison.Ordinal))
        {
            if (at > 0 && char.IsLetterOrDigit(text[at - 1])) continue;
            int length = Math.Min(MaxPayload, text.Length - at);
            int lineBreak = text.AsSpan(at, length).IndexOfAny('\r', '\n');
            if (lineBreak >= 0) length = lineBreak;
            int gui = text.IndexOf(Gui, at, length, StringComparison.OrdinalIgnoreCase);
            if (gui < 0) continue;
            var crc = Crc.Match(text, gui, at + length - gui);
            if (!crc.Success) continue;
            int end = crc.Index + crc.Length;
            hits.Add(new BrHit(at, end - at, text.Substring(at, end - at), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
            at = end - 1;
        }

        BrHits.Add(hits, Evp, text, v => v.ToLowerInvariant(), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// Bank account next to a label: an account number (Level 3) or a branch, "agência" (Level 2). No official format or check digit rule for either was found in the Banco
/// Central documents read, so both are label-required shapes; an amount (digits followed by a decimal or thousands part) is not read.
/// </summary>
public static class BrBankAccount
{
    private const string AccountValue = @"[0-9]{4,13}(?:" + BrPatterns.Hy + "[0-9X])?";

    private static readonly Regex Account = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:(?:conta[ ](?:corrente|poupan(?:ç|c\u0327?)a|banc(?:á|a\u0301?)ria|sal(?:á|a\u0301?)rio)|c/c)" + BrPatterns.GapOpt + "|conta" + BrPatterns.HolderQualifier + BrPatterns.GapReq + ")" +
        BrPatterns.Start + "(?<v>" + AccountValue + ")" + BrPatterns.End + @"(?!,\p{N})", ignoreCase: true);

    private static readonly Regex Branch = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:ag(?:ê|e\u0302?)ncia|ag\.)" + BrPatterns.GapOpt + BrPatterns.Start + "(?<v>[0-9]{3,5}(?:" + BrPatterns.Hy + "[0-9X])?)" + BrPatterns.End, ignoreCase: true);

    // "Ag 1234 CC 12345-6": the short forms are evidence only together.
    private static readonly Regex Pair = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:ag(?:ê|ê?)ncia|ag\.?)[ ]{0,3}:?[ ]{0,3}(?<g>[0-9]{3,5}(?:-[0-9X])?)[ ,;/|\-]{1,5}(?:c/c|cc|c\.c\.|conta)\.?[ ]{0,3}:?[ ]{0,3}(?<v>" + AccountValue + ")" + BrPatterns.End + @"(?!,\p{N})",
        ignoreCase: true);

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        foreach (Match m in Pair.Matches(text))
        {
            var branch = m.Groups["g"];
            var account = m.Groups["v"];
            hits.Add(new BrHit(account.Index, account.Length, BrPatterns.Compact(account.Value), RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC));
            hits.Add(new BrHit(branch.Index, branch.Length, BrPatterns.Compact(branch.Value), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        BrHits.Add(hits, Account, text, BrPatterns.Compact, RiskLevel.Level3, DetectionConfidence.High, ResolutionEvidence.SC);
        BrHits.Add(hits, Branch, text, BrPatterns.Compact, RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC);
        BrHits.Repeat(hits, text, h => h.Canonical);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// Brazilian telephone numbers (Anatel Resolução 749/2022): a two-digit area code (Código Nacional) with no zero, then a fixed number of 8 digits starting 2-6 or a mobile
/// number of 9 digits starting 7-9, and "+55" from abroad. The first digit decides the length, so what follows a number never changes where it ends. Without a phone label:
/// "+55" forms, "(DD)" forms, and "DD" followed by a subscriber number with its hyphen. Behind a label also a number without area code or written together. Non-geographic
/// numbers (0800, 0300 …) belong to organisations and are not read.
/// </summary>
public static class BrPhone
{
    private const string Area = "[1-9]{2}";

    private const string Sep = "(?:" + BrPatterns.Blank + @"|\.|" + BrPatterns.Hy + ")";

    private const string Mobile = "[7-9]" + BrPatterns.Blank + "?[0-9]{4}" + Sep + "?[0-9]{4}";

    private const string Fixed = "[2-6][0-9]{3}" + Sep + "?[0-9]{4}";

    private const string Subscriber = "(?:" + Mobile + "|" + Fixed + ")";

    private const string Intl = @"(?:\+|00)" + BrPatterns.Blank + "?55" + Sep + "?";

    private static readonly Regex International = BrPatterns.Make(
        @"(?<![\p{L}\p{N}+])(?<v>" + Intl + @"(?:\(0?" + Area + @"\)|" + Area + ")" + Sep + "?" + Subscriber + ")" + BrPatterns.End);

    private static readonly Regex Bracketed = BrPatterns.Make(
        @"(?<![\p{L}\p{N}+])(?<v>\(0?" + Area + @"\)" + BrPatterns.Blank + "{0,2}" + Subscriber + ")" + BrPatterns.End);

    // Without brackets the subscriber number must carry its hyphen, and the area code must not be the tail of a date, a decimal or a longer number.
    private static readonly Regex Spaced = BrPatterns.Make(
        BrPatterns.Start + @"(?<!\+)(?<v>" + Area + "(?:" + BrPatterns.Blank + "|" + BrPatterns.Hy + ")(?:[7-9]" + BrPatterns.Blank + "?[0-9]{4}|[2-6][0-9]{3})" + BrPatterns.Hy + "[0-9]{4})" + BrPatterns.End);

    // Matches (empty) where the two characters that follow are the month of "d/MM" or "yyyy/MM".
    private static readonly Regex AfterDateSlash = BrPatterns.Make(@"\G(?<=(?<![0-9\-])(?:[0-9]{1,2}|(?:19|20)[0-9]{2})/)");

    private const string Label =
        @"(?:telefones?(?:[ ](?:fixo|celular))?|tel\.?|fones?|celular(?:es)?|cel\.?|whats(?:app)?|zap|contatos?|ligue|fax|phone|mobile)";

    private static readonly Regex Labelled = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])" + Label + BrPatterns.GapOpt + @"(?<![\p{N}])(?<v>(?:" + Intl + @")?(?:(?:\(0?" + Area + @"\)|0?" + Area + ")" + Sep + "?)?" + Subscriber + ")" + BrPatterns.End,
        ignoreCase: true);

    // A Pix key that is a phone number: only with its area code (a shorter run after "Pix" is not evidence of a phone).
    private static readonly Regex PixPhone = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:chave[ ])?pix" + BrPatterns.GapOpt + @"(?<![\p{N}])(?<v>(?:\(0?" + Area + @"\)|" + Area + ")" + Sep + "?" + Mobile + ")" + BrPatterns.End, ignoreCase: true);

    private static string Canonical(string written)
    {
        string digits = BrPatterns.Digits(written);
        bool international = written[0] == '+' || digits.StartsWith("00", StringComparison.Ordinal);
        if (international) digits = digits.StartsWith("00", StringComparison.Ordinal) ? digits[4..] : digits[2..];
        if (digits.Length is 11 or 12 && digits[0] == '0') digits = digits[1..];
        return digits.Length >= 10 ? "+55" + digits : digits;
    }

    private static bool IsStartOfGroupsOfFour(string text, int start, int length)
    {
        string written = text.Substring(start, length);
        if (written.Contains('-') || written.Contains('+') || written.Contains('(') || written.Contains('.')) return false;
        string digits = BrPatterns.Digits(written);
        if (digits.Length != 8 || !written.Contains(' ') || written.IndexOf(' ') != 4) return false;       // "NNNN NNNN": the first group of four, a blank, the second
        int next = start + length;
        if (next + 5 > text.Length || text[next] != ' ') return false;
        for (int i = 1; i <= 4; i++)
        {
            if (!char.IsAsciiDigit(text[next + i])) return false;
        }


        // The third group is the end of the run: no more digit, and no further group after a blank (a longer run is not a twelve-digit identifier and is left as it was read).
        int after = next + 5;
        if (after < text.Length)
        {
            if (char.IsAsciiDigit(text[after])) return false;
            if (text[after] == ' ' && after + 1 < text.Length && char.IsAsciiDigit(text[after + 1])) return false;
        }

        // Only a run that the India reading would itself read (the first digit 2-9 and a valid check digit) is left to it: a Brazilian landline followed by a year ("3456 7890 2024")
        // is read as before, also when no India reading exists.
        return IsGroupedAadhaarShape(digits + text.Substring(next + 1, 4));
    }

    // The Verhoeff check (the published algorithm), restated here because the Brazil pack cannot depend on the India pack; the same rule as InAadhaar.IsValid.
    private static readonly int[,] VerhoeffD =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 2, 3, 4, 0, 6, 7, 8, 9, 5 }, { 2, 3, 4, 0, 1, 7, 8, 9, 5, 6 }, { 3, 4, 0, 1, 2, 8, 9, 5, 6, 7 }, { 4, 0, 1, 2, 3, 9, 5, 6, 7, 8 },
        { 5, 9, 8, 7, 6, 0, 4, 3, 2, 1 }, { 6, 5, 9, 8, 7, 1, 0, 4, 3, 2 }, { 7, 6, 5, 9, 8, 2, 1, 0, 4, 3 }, { 8, 7, 6, 5, 9, 3, 2, 1, 0, 4 }, { 9, 8, 7, 6, 5, 4, 3, 2, 1, 0 },
    };

    private static readonly int[,] VerhoeffP =
    {
        { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 }, { 1, 5, 7, 6, 2, 8, 3, 0, 9, 4 }, { 5, 8, 0, 3, 7, 9, 6, 1, 4, 2 }, { 8, 9, 1, 6, 0, 4, 3, 5, 2, 7 },
        { 9, 4, 5, 3, 1, 2, 6, 8, 7, 0 }, { 4, 2, 8, 6, 5, 7, 3, 9, 0, 1 }, { 2, 7, 9, 3, 8, 0, 6, 4, 1, 5 }, { 7, 0, 4, 6, 9, 1, 3, 2, 5, 8 },
    };

    private static bool IsGroupedAadhaarShape(string twelveDigits)
    {
        if (!BrPatterns.AllDigits(twelveDigits, 12) || twelveDigits[0] < '2') return false;
        int c = 0;
        for (int i = 0; i < 12; i++) c = VerhoeffD[c, VerhoeffP[i % 8, twelveDigits[11 - i] - '0']];
        return c == 0;
    }

    // "21 2024-2025" is a range of years far more often than a fixed line without brackets.
    private static bool IsYearRange(string written)
    {
        string digits = BrPatterns.Digits(written);
        return digits.Length is 8 or 10 && IsYear(digits.AsSpan(digits.Length - 8, 4)) && IsYear(digits.AsSpan(digits.Length - 4, 4));

        static bool IsYear(ReadOnlySpan<char> s) => s.StartsWith("19") || s.StartsWith("20");
    }

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        BrHits.Add(hits, International, text, Canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S);
        foreach (Match m in Labelled.Matches(text))
        {
            var v = m.Groups["v"];
            // Eight or nine digits with no area code and no hyphen, followed by a blank and one more group of four digits, are the start of a longer number written in groups of
            // four (a twelve-digit identifier), not a Brazilian phone number: the number is left to the reading that has the whole of it (0.4.4, after a review with Brazil and India both on).
            if (IsStartOfGroupsOfFour(text, v.Index, v.Length)) continue;
            if (IsYearRange(v.Value)) continue;
            hits.Add(new BrHit(v.Index, v.Length, Canonical(v.Value), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        BrHits.Add(hits, PixPhone, text, v => BrCpf.IsValid(BrPatterns.Digits(v)) ? null : Canonical(v), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC);
        BrHits.Add(hits, Bracketed, text, Canonical, RiskLevel.Level2, DetectionConfidence.High, ResolutionEvidence.S);
        foreach (Match m in Spaced.Matches(text))
        {
            var v = m.Groups["v"];
            if (IsYearRange(v.Value)) continue;
            // "12/11 91234-5678": the two digits are the end of a date, not an area code. The date is left as written and the subscriber number is still protected.
            int skip = AfterDateSlash.IsMatch(text, v.Index) ? 3 : 0;
            hits.Add(new BrHit(v.Index + skip, v.Length - skip, Canonical(v.Value[skip..]), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.S));
        }

        BrHits.Repeat(hits, text, h => h.Canonical.StartsWith("+55", StringComparison.Ordinal) ? h.Canonical[3..] : h.Canonical);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// Address on one line: a street type (Rua, Avenida, Travessa …), its name and a house number (or "s/n"), then optionally a complement, up to three capitalised parts
/// (district, city, state) and the CEP. A CEP alone is read only next to the word "CEP" and only as a question (Level 1): it names a street section, not a dwelling. The
/// CEP is eight digits, written NNNNN-NNN (Correios). No postal database is embedded.
/// </summary>
public static class BrAddress
{
    private const string Word = @"\p{Lu}[\p{L}\p{M}.'’]{0,24}";

    private const string Particle = "(?:da|de|do|das|dos|e)";

    private static readonly Regex Core = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?:(?i:Rua|Avenida|Travessa|Alameda|Pra(?:ç|c\u0327?)a|Rodovia|Estrada|Largo|Viela|Beco)|R\.|Av\.?|Tv\.|Al\.|P(?:ç|c\u0327?)a\.?|Rod\.|Estr\.)" +
        @"(?:[ ]{1,2}(?:" + Particle + "|" + Word + @"|[0-9]{1,4}(?=[ ]de[ ]))){1,7}" +
        // The number follows a comma or "nº"; after a blank alone it must not be a count ("Rua Principal 2 carros").
        @"(?:(?:[ ]{0,2},[ ]{0,2}(?i:n[º°.]{0,2}[ ]{0,2})?|[ ]{1,2}(?i:n[º°.]{1,2}[ ]{0,2}))(?:(?:[0-9]{1,3}\.[0-9]{3}|[0-9]{1,5})[A-Za-z]?|(?i:s/n))(?![\p{L}\p{N}])|[ ]{1,2}(?:(?:[0-9]{1,3}\.[0-9]{3}|[0-9]{1,5})[A-Za-z]?(?![\p{L}\p{N}])(?![ ]{1,3}\p{Ll})|(?i:s/n)(?![\p{L}\p{N}])))" +
        @"(?![.,/:]\p{N})" +
        @"(?:[ ]{0,2}[,\-\u2013][ ]{0,2}(?:(?i:apto?\.?|apartamento|sala|bloco|casa|andar|conj\.?|loja)[ ]{0,2}[0-9A-Z]{1,5}(?![\p{L}\p{N}])|[0-9]{1,3}[º°ª]?[ ](?i:andar)(?![\p{L}\p{N}]))){0,3}");

    private static readonly Regex Part = BrPatterns.Make(
        @"\G[ ]{0,2}(?:[,\-\u2013/])[ ]{0,2}(?<w>" + Word + @")(?:[ ](?:" + Particle + "|" + Word + @")){0,4}(?![\p{L}\p{N}])(?![ ]{0,2}[:=])");

    private static readonly Regex TrailingCep = BrPatterns.Make(
        @"\G[ ]{0,2}[,\-\u2013]?[ ]{0,2}(?:(?i:CEP)[ ]{0,2}:?[ ]{0,2})?[0-9]{2}\.?[0-9]{3}" + BrPatterns.Hy + @"?[0-9]{3}(?![\p{L}\p{N}])");

    private static readonly Regex LabelledCep = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])CEP" + BrPatterns.GapOpt + BrPatterns.Start + @"(?<v>[0-9]{2}\.?[0-9]{3}" + BrPatterns.Hy + "?[0-9]{3})" + BrPatterns.End, ignoreCase: true);

    // The federative units. The district, city and state after the number are taken only when the run ends in one of these or in a CEP: without such an anchor the
    // capitalised words after a number cannot be told apart from the next piece of information.
    private static readonly HashSet<string> States = new(StringComparer.Ordinal)
    {
        "AC", "AL", "AP", "AM", "BA", "CE", "DF", "ES", "GO", "MA", "MT", "MS", "MG", "PA", "PB", "PR", "PE", "PI", "RJ", "RN", "RS", "RO", "RR", "SC", "SP", "SE", "TO",
    };

    private const int MaxParts = 4;

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        foreach (Match m in Core.Matches(text))
        {
            int end = m.Index + m.Length;
            int at = end;
            for (int parts = 0; parts <= MaxParts; parts++)
            {
                var cep = TrailingCep.Match(text, at);
                if (cep.Success)
                {
                    end = cep.Index + cep.Length;
                    break;
                }

                var part = parts < MaxParts ? Part.Match(text, at) : Match.Empty;
                if (!part.Success) break;
                at = part.Index + part.Length;
                if (States.Contains(part.Groups["w"].Value)) end = at;
            }

            while (end > m.Index && text[end - 1] == '.') end--;

            hits.Add(new BrHit(m.Index, end - m.Index, text.Substring(m.Index, end - m.Index).ToUpperInvariant(), RiskLevel.Level2, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }

        BrHits.Add(
            hits, LabelledCep, text, v => BrPatterns.AllSame(BrPatterns.Digits(v)) ? null : BrPatterns.Digits(v),
            RiskLevel.Level1, DetectionConfidence.Medium, ResolutionEvidence.SC);
        return BrHits.Merge(hits);
    }
}

/// <summary>
/// Name next to a label with a real separator, or after an honorific. Labels that name a person's name ("nome completo", "nome do titular", "sobrenome" …) are Level 2; role
/// words ("titular", "cliente", "paciente", "beneficiário") need at least two words; a bare "nome" and honorifics are only a question (Level 1). A name ends before the
/// label of the next field. Names without a label or an honorific are not read.
/// </summary>
public static class BrName
{
    private const string Token = @"\p{Lu}[\p{L}\p{M}'’\-]{0,24}";

    private const string Tokens = Token + "(?:[ ](?:(?:da|de|do|das|dos|e)[ ])?" + Token + "){0,5}";

    private static readonly Regex Specific = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?i:nome[ ]completo|nome[ ]d[oae][ ](?:cliente|paciente|titular|benefici(?:á|a\u0301?)ri[oa]|m(?:ã|a\u0303?)e|pai|recebedor)|primeiro[ ]nome|(?:ú|u\u0301?)ltimo[ ]nome|sobrenome)" +
        BrPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Role = BrPatterns.Make(
        @"(?<![\p{L}\p{N}])(?i:titular|cliente|paciente|benefici(?:á|a\u0301?)ri[oa]|favorecido|recebedor)" + BrPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Generic = BrPatterns.Make(@"(?<![\p{L}\p{N}])(?i:nome)" + BrPatterns.GapReq + "(?<v>" + Tokens + ")");

    private static readonly Regex Honorific = BrPatterns.Make(@"(?<![\p{L}\p{N}.])(?:Sr|Sra|Srta|Dr|Dra|Profa?|Dona)\.?[ ](?<v>" + Tokens + ")");

    private static readonly HashSet<string> Stop = new(StringComparer.OrdinalIgnoreCase)
    {
        "CPF", "CNPJ", "RG", "CNH", "CNS", "PIS", "CEP", "Pix", "Endereço", "Endereco", "Telefone", "Celular", "Fone", "Email", "E-mail", "Data", "Nascimento", "Conta",
        "Agência", "Agencia", "Passaporte", "Nome", "Sobrenome", "Banco", "Chave", "Rua", "Avenida", "WhatsApp", "Contato",
    };

    private static void Add(List<BrHit> hits, Regex pattern, string text, int minimumWords, RiskLevel level)
    {
        foreach (Match m in pattern.Matches(text))
        {
            var v = m.Groups["v"];
            // Keep the leading words up to the first one that names another field; a trailing particle is not part of the name.
            string value = v.Value;
            int end = 0, pos = 0, words = 0;
            while (pos < value.Length)
            {
                int next = value.IndexOf(' ', pos);
                string token = next < 0 ? value[pos..] : value[pos..next];
                int after = v.Index + (next < 0 ? value.Length : next);
                if (Stop.Contains(token) || (after < text.Length && text[after] is ':' or '=')) break;     // the label of the next field
                if (char.IsUpper(token[0]))
                {
                    end = next < 0 ? value.Length : next;
                    words++;
                }

                if (next < 0) break;
                pos = next + 1;
            }

            if (words < minimumWords) continue;
            hits.Add(new BrHit(v.Index, end, value[..end], level, DetectionConfidence.Medium, ResolutionEvidence.SC));
        }
    }

    internal static IReadOnlyList<BrHit> Scan(string text)
    {
        var hits = new List<BrHit>();
        Add(hits, Specific, text, 1, RiskLevel.Level2);
        Add(hits, Role, text, 2, RiskLevel.Level2);
        Add(hits, Generic, text, 1, RiskLevel.Level1);       // Level 1 + Medium = the user is asked (Low would be a Bypass)
        Add(hits, Honorific, text, 1, RiskLevel.Level1);
        return BrHits.Merge(hits);
    }
}
