using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Detection.Detectors;

/// <summary>
/// PRIVON 0.6.1 (B4) -- a Korean road-name or lot-number address that stands behind a label ("주소: …", "배송지 …"). An address with no label is not read.
///
/// The value is read from its start: an optional five-digit postal code, the province, city, county and district words, then a road name and its number (also
/// "…로 123번길 45-6") or, behind at least one of those region words, a village name and lot number; building dong, floor and unit numbers and one parenthesized remark
/// belong to it. It ends there, so a phone number or a sentence that follows stays outside. A region with no number is not an address. Level 2.
/// </summary>
public sealed class KoreanAddressDetector : IDetector
{
    public string Name => "KoreanAddressDetector";

    public PiiType PiiType => global::Privon.Detection.PiiType.Address;

    public DetectorId Id { get; } = DetectorId.Create("kr.address");

    public int ResolutionRank => 320;

    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private static readonly Regex Label = new(@"주[ ]?소지|주[ ]?소|거주지|배송지|받는[ ]?곳|소재지|자택", RegexOptions.Compiled);

    // After the label: a separator, a line break, the subject particle or a blank. The value shape below carries the evidence.
    private static readonly Regex Boundary = new(
        @"\G(?:[ ]?\([^()\r\n]{1,10}\))?(?:은|는)?[ \t]{0,6}(?:[:：=|,、\t\]\)】〉>]|\r?\n)?[ \t]{0,6}(?:\r?\n[ \t]{0,6})?(?:\|[ \t]{0,6})?",
        RegexOptions.Compiled);

    private const string Gap = @"[ \t]{0,2}";
    private const string Number = @"\d{1,5}(?:-\d{1,4})?";

    private const string Province =
        @"(?:서울(?:특별시|시)?|(?:부산|대구|인천|광주|대전|울산)(?:광역시|시)?|세종(?:특별자치시|시)?|경기도?|강원(?:특별자치도|도)?|충청[남북]도|충[남북]|" +
        @"전라[남북]도|전북(?:특별자치도)?|전남|경상[남북]도|경[남북]|제주(?:특별자치도|도)?)(?![가-힣])";

    // Not the start of a count, a date or an amount ("앞으로 3일", "순서대로 2개").
    private const string NotAQuantity = @"(?!\d)(?![ ]?(?:일|개월|년|월|시간|시|분|초|개|건|원|명|회|차|배|%|만|억))";

    private const string Detail =
        @"(?:,?" + Gap + @"(?:[가-힣A-Za-z0-9]{1,12}(?:아파트|빌딩|타워|빌라|오피스텔|하우스|센터|타운|파크|맨션|연립)" + Gap + @")?(?:지하[ ]?)?\d{1,4}(?:동|층|호)(?![가-힣]))*" +
        @"(?:" + Gap + @"\([가-힣0-9 ,.]{1,30}\))?";

    private static readonly Regex Value = new(
        @"\G(?<address>(?:\(?\d{5}\)?" + Gap + @")?" +
        @"(?<province>" + Province + Gap + @")?" +
        @"(?<district>(?:[가-힣]{1,8}(?:시|군|구)(?![가-힣])" + Gap + @"){0,3})" +
        @"(?<town>(?:[가-힣0-9]{1,8}(?:읍|면)(?![가-힣])" + Gap + @")?)" +
        @"(?:(?<road>[가-힣A-Za-z0-9·.]{1,15}(?:로|길))" + Gap + Number + @"(?:번?길" + Gap + Number + @")?" +
        @"|(?<lot>[가-힣0-9]{1,8}(?:동|리|가)" + Gap + @"(?:산[ ]?)?" + Number + @"(?:번지)?))" +
        NotAQuantity + Detail + @")",
        RegexOptions.Compiled);

    // "주소" behind one of these is the address of something else.
    private static readonly HashSet<string> OtherAddresses = new(StringComparer.OrdinalIgnoreCase)
    {
        "이메일", "메일", "전자우편", "IP", "MAC", "웹", "홈페이지", "URL", "사이트", "링크", "지갑", "메모리", "서버", "네트워크", "블록체인", "원격", "도메인", "접속", "계정", "코인",
    };

    // Adverbs that end like a road name.
    private static readonly HashSet<string> NotRoads = new(StringComparer.Ordinal)
    {
        "서로", "새로", "바로", "따로", "주로", "별로", "실제로", "대로", "그대로", "순서대로", "마음대로", "때때로", "스스로", "함부로", "홀로", "진짜로", "정말로",
    };

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string text = context.View.Text;
        var results = new List<DetectionCandidate>();
        int resume = 0;

        foreach (Match label in Label.Matches(text))
        {
            if (label.Index < resume) continue;
            if (IsSomethingElse(text, label.Index)) continue;

            var boundary = Boundary.Match(text, label.Index + label.Length);
            if (boundary.Length == 0) continue;   // the label runs into the next word ("주소록")

            var value = Value.Match(text, boundary.Index + boundary.Length);
            if (!value.Success) continue;

            bool region = value.Groups["province"].Success || value.Groups["district"].Length > 0 || value.Groups["town"].Length > 0;
            if (value.Groups["lot"].Success && !region) continue;
            if (value.Groups["road"] is { Success: true } road && (NotRoads.Contains(road.Value) || road.Value.EndsWith("으로", StringComparison.Ordinal))) continue;

            var address = value.Groups["address"];
            results.Add(new DetectionCandidate(
                global::Privon.Detection.PiiType.Address,
                context.View.IndexMap.ToRawSpan(address.Index, address.Length),
                RiskLevel.Level2,
                DetectionConfidence.High,
                new CanonicalValue(global::Privon.Detection.PiiType.Address, string.Join(' ', address.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))),
                Name,
                DetectorId: Id,
                Evidence: ResolutionEvidence.C,
                ResolutionRank: ResolutionRank));
            resume = address.Index + address.Length;
        }

        return results;
    }

    private static bool IsSomethingElse(string text, int labelStart)
    {
        int end = labelStart;
        if (end > 0 && text[end - 1] == ' ') end--;
        int start = end;
        while (start > 0 && end - start < 8 && char.IsLetter(text[start - 1])) start--;
        return start != end && OtherAddresses.Contains(text[start..end]);
    }
}
