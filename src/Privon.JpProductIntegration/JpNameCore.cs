using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;

namespace Privon.JpProductIntegration;

// PRIVON 0.4.1 (041-JP-WP01R2). The labelled-name core, split out of JpCores.cs. A name is protected without asking only behind an explicit boundary (a separator, a tab, a
// line break, brackets) or when the label of the next field follows it on the line; adjacent text, a header cell and ordinary sentences are never names.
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

    // Connectives and instructions that begin a phrase, never a name ("氏名または名称", "名前を付けて保存"): rejected as the start of a value in every mode.
    private static readonly string[] ConnectiveStarts =
    [
        "及び", "および", "又は", "または", "若しくは", "もしくは", "並びに", "ならびに",
        "を入力", "を記入", "を教え", "を付け", "を確認", "を選択", "を変更", "を保存", "を登録", "を表示",
    ];

    // Function words. A bare one is never a name. As the START of a longer value they are rejected outside a structured field with a specific label, but inside one a real
    // name may begin with them ("等々力", "からさわ"), so there they are not.
    private static readonly string[] FunctionWords = ["など", "等", "から", "まで", "について", "として", "による", "における", "に関"];

    // The labels of OTHER fields of a form or a table header. A value equal to one is a header cell, not a name; a name stops before one that follows it on the same line.
    // A closed list of explicit non-name field names -- no suffix rule, so a real name is never refused by its ending.
    internal static readonly HashSet<string> FieldWords = new(StringComparer.Ordinal)
    {
        "住所", "ご住所", "住まい", "電話", "電話番号", "お電話番号", "携帯", "携帯電話", "携帯番号", "連絡先", "ご連絡先", "生年月日", "誕生日", "年齢", "性別", "メール", "メールアドレス",
        "部署", "所属", "役職", "職業", "会社", "会社名", "勤務先", "学校", "学年", "出身", "本籍", "郵便番号", "郵便", "国籍", "備考", "年収", "続柄", "身長", "体重",
        "口座", "口座番号", "マイナンバー", "個人番号", "旅券番号", "パスポート", "免許証", "運転免許証", "在留カード",
        "氏名", "名前", "お名前", "ご氏名", "姓名", "フルネーム", "ふりがな", "フリガナ", "ヨミガナ", "よみがな",
    };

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
        bool structured = boundary is Boundary.Explicit or Boundary.Bracket;

        if (t[start] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z'))
        {
            // Latin-script names are read only after a Japanese specific label and an explicit boundary (氏名: Taro Yamada).
            if (kind is not (LabelKind.Specific or LabelKind.Reading) || !structured) return null;
            return ReadLatin(t, start, RiskLevel.Level2, DetectionConfidence.High, boundary, closer);
        }

        // Up to three tokens (family name, given name, ...) of Japanese name characters, a single blank between them. The label of the NEXT field ends the name ("山田 太郎 住所 ..."):
        // it is not part of it and it is evidence that this line is a record of labelled fields. A token longer than any name, or a fourth name token, means this is not a
        // name: refuse it rather than cut it (a half-protected value is worse than a refused one).
        int pos = start;
        int end = start;
        int tokens = 0;
        bool fieldFollows = false;
        while (true)
        {
            int tokenEnd = ReadToken(t, pos, out int runes);
            if (runes == 0) break;
            if (runes > MaxTokenChars) return null;
            tokens++;
            end = tokenEnd;
            if (tokenEnd + 1 < t.Length && t[tokenEnd] == ' ' && IsNameCharAt(t, tokenEnd + 1))
            {
                int nextEnd = ReadToken(t, tokenEnd + 1, out _);
                if (FieldWords.Contains(t.Substring(tokenEnd + 1, nextEnd - tokenEnd - 1)))
                {
                    fieldFollows = true;
                    break;
                }

                if (tokens == MaxTokens) return null;
                pos = tokenEnd + 1;
                continue;
            }

            break;
        }

        if (tokens == 0) return null;

        // A bare blank is no boundary -- unless the name is followed by the label of the next field ("氏名 山田太郎 生年月日 ..."): then it is one line of a labelled record.
        if (fieldFollows && boundary == Boundary.SpaceOnly)
        {
            boundary = Boundary.Explicit;
            structured = true;
        }

        bool askOnly = generic || boundary is Boundary.Particle or Boundary.SpaceOnly;
        var level = askOnly ? RiskLevel.Level1 : RiskLevel.Level2;
        var confidence = askOnly ? DetectionConfidence.Medium : DetectionConfidence.High;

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

        string raw = t.Substring(start, valueEnd - start);
        string bare = string.Concat(raw.Where(ch => ch != ' '));
        if (NotNames.Contains(bare) || FieldWords.Contains(bare) || Array.IndexOf(Copulas, bare) >= 0 || Array.IndexOf(Honorifics, bare) >= 0
            || Array.IndexOf(FunctionWords, bare) >= 0) return null;
        foreach (var connective in ConnectiveStarts)
        {
            if (bare.StartsWith(connective, StringComparison.Ordinal)) return null;
        }

        // Inside a structured field with a specific label a real name may begin with a function word (等々力, からさわ); elsewhere a value that begins with one is a phrase.
        if (!(structured && !generic))
        {
            string firstToken = raw.Split(' ')[0];
            foreach (var word in FunctionWords)
            {
                if (word.Length >= 2 ? bare.StartsWith(word, StringComparison.Ordinal) : firstToken == word) return null;
            }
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
            if (q < t.Length && t[q] is not ('\n' or '\r' or '|' or '\t' or ',' or '\u3001')) return null;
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
