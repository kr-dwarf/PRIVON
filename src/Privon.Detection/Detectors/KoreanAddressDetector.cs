using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Detection.Detectors;

/// <summary>
/// PRIVON 0.6.1 (B4) -- a Korean road-name or lot-number address that stands behind a label ("주소: …", "배송지 …"). An address with no label is not read, and a comma
/// after the label is no boundary.
///
/// The value is read from its start: a postal code, the country, the province, city, county and district words, then a road name and its number ("…로 123번길 45-6",
/// "…로3가 12-3"), or -- behind a region word -- a village name and lot number, or a village, a housing complex, dong and unit. Building names followed by a dong,
/// floor or unit, a "101-1203" behind a comma and a parenthesized remark belong to it. A house number never begins with 0 and is not read where a longer number goes on
/// after it (a phone number, an IP address, an account), so those stay whole. A region with no number is not an address.
///
/// Level 2 with a province, city, district or village word. A road and number alone ("주소: 테헤란로 152") is Level 1: the user is asked, since "…로 2번" is also how
/// ordinary sentences end.
/// </summary>
public sealed class KoreanAddressDetector : IDetector
{
    public string Name => "KoreanAddressDetector";

    public PiiType PiiType => global::Privon.Detection.PiiType.Address;

    public DetectorId Id { get; } = DetectorId.Create("kr.address");

    public int ResolutionRank => 320;

    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private static readonly Regex Label = new(@"주[ ]?소지|주[ ]?소|거주지|배송지|받는[ ]?곳|소재지|자택");

    // After the label: the closing quote or emphasis of a key, a short remark, a particle; a separator, a table cell, a line break or a blank; an opening quote.
    private static readonly Regex Boundary = new(
        @"\G(?:[""'”’]|\*{1,2}|_{1,2})?(?:[ ]?\([^()\r\n]{1,10}\))?(?:은|는|가)?[ \t]{0,6}(?:[:：=](?:\*{1,2})?|[|\t\]\)】〉>\-–—]|\r?\n)?" +
        @"[ \t]{0,6}(?:\r?\n[ \t]{0,6})?(?:\|[ \t]{0,6})?(?:\*{1,2}[ \t]{0,3})?[""'“‘「]?");

    private const string Gap = @"[ \t]{0,2}";
    private const string RegionGap = @"[ \t]{0,2},?[ \t]{0,2}";
    private const string Number = @"[1-9]\d{0,4}(?:-[1-9]\d{0,3})?";

    private const string Province =
        @"(?:서울(?:특별시|시)?|(?:부산|대구|인천|광주|대전|울산)(?:광역시|시)?|세종(?:특별자치시|시)?|경기도?|강원(?:특별자치도|도)?|충청[남북]도|충[남북]|" +
        @"전라[남북]도|전북(?:특별자치도)?|전남|경상[남북]도|경[남북]|제주(?:특별자치도|도)?)(?![가-힣])";

    // A road name that carries the city or district inside it ("서울특별시강남구테헤란로"), written without blanks.
    private static readonly Regex UnspacedRegion = new(@"^[가-힣]{1,10}(?:특별시|광역시|시|군|구)[가-힣0-9]{1,12}(?:로|길)");

    // What goes on after a house number is another value: more digits, a dotted, dashed, colon or slash part, an e-mail address, the groups of a card or account
    // (a phone number after a blank begins with 0 and leaves the house number as it is).
    // "152/101동" goes on with the building, not with another number.
    private const string NotContinued = @"(?!\d)(?![-.:][0-9A-Za-z])(?!/(?![0-9]{1,4}[ ]?[동층호])[0-9A-Za-z])(?!@)(?![A-Za-z])(?![ ](?!(?:19|20)\d\d[-./ ]\d)[1-9]\d{1,5}[ -]\d{2,6}[ -]\d{2,})";

    // A unit may be followed by the words that end a sentence or a particle ("1203호입니다", "1203호로"), not by another word ("2호선").
    private const string UnitEnd = @"(?:(?![가-힣])|(?=(?:입니다|이에요|예요|이요|요|으로|로|에서|에|까지|부터|이며|이고|인데|은|는|이|을|를|의|와|과)(?![가-힣])))";

    private const string UnitBody = @"(?:제[ ]?)?(?:지하[ ]?)?(?:[A-Za-z][1-9]?\d{0,3}|[1-9]\d{0,3})(?:동|층|호)";

    private const string Unit = UnitBody + UnitEnd;

    // Behind other words ("래미안아파트 101동") only a unit that nothing is attached to: "내일 오후 3층에서" is the sentence going on.
    private const string NamedUnit = @"(?:[가-힣A-Za-z0-9·]{1,15}[ ]{1,2}){1,2}" + UnitBody + @"(?![가-힣])";

    private const string DongHo = @"(?:제[ ]?)?(?:[A-Za-z]|[1-9]\d{0,3})동[ ]{0,2}(?:제[ ]?)?[1-9]\d{0,3}호" + UnitEnd;

    // "101-1203" written for a building and a unit: a year or a phone number is not shaped like it.
    private const string DashedUnit = @"[1-9]\d{1,2}-[1-9]\d{2,3}(?!\d)(?![-.]\d)(?:호)?" + UnitEnd;

    private const string Detail =
        @"(?:[,/]?" + Gap + Unit +
        @"|[,/]?" + Gap + NamedUnit +
        @"|," + Gap + @"[1-9]\d{0,3}-[1-9]\d{0,4}(?!\d)(?![-.]\d)" +
        @"|[ ]{1,2}" + DashedUnit +
        @"|(?<=[0-9A-Za-z]동)[ ]{1,2}[1-9]\d{2,3}(?![\d가-힣-])(?![.]\d)" +            // "101동 1203"
        @"|(?:[ \t]{0,2}\r?\n[ \t]{0,6}|\.[ ]{0,2})" + DongHo +                          // the building on the next line
        @"|" + Gap + @"\((?=[^()\r\n]{0,30}[가-힣])[가-힣A-Za-z0-9 ,.·\-]{1,30}\)){0,8}";

    // Compiled on purpose, unlike the expressions around it (0.6.2): interpreted, repeated short address labels take it past five seconds.
    private static readonly Regex Value = new(
        @"\G(?<address>" +
        @"(?:(?:\(?우\)|우편번호[ ]?[:：]?)[ ]{0,2})?(?:[\(\[]?\d{5}[\)\]]?[ ]{0,2},?[ ]{0,2}(?:\r?\n[ \t]{0,6})?)?(?:대한민국[ ]{1,2})?" +
        @"(?<province>" + Province + RegionGap + @")?" +
        @"(?<district>(?:[가-힣]{1,8}(?:시|군|구)(?![가-힣])" + RegionGap + @"){0,3})" +
        @"(?<town>(?:[가-힣0-9]{1,8}(?:읍|면)(?![가-힣])" + Gap + @")?)" +
        @"(?:(?<road>[가-힣A-Za-z0-9·.]{1,15}(?:로|길)(?:[ ]?\d{1,2}가(?![가-힣]))?)" + Gap + @"(?<number>" + Number + @")(?:[가번]?길" + Gap + Number + @")?" + NotContinued +
        @"|(?<lot>[가-힣0-9]{1,8}(?:동|리|가)" + Gap + @"(?:산[ ]?)?" + Number + @"(?:번지)?)" + NotContinued +
        @"|(?<complex>(?:[가-힣0-9]{1,8}(?:동|읍|면|리)(?![가-힣])" + Gap + @")?(?:[가-힣A-Za-z0-9·]{1,15}[ ]{1,2}){1,2}(?:" + DongHo + @"|" + DashedUnit + @")))" +
        @"(?<core>)" + Detail + @")",
        RegexOptions.Compiled);

    // Behind a road with no region word, a unit makes the number a count ("버스로 3정거장").
    private static readonly Regex Quantity = new(
        @"\G[ ]?(?:일|개월|년|월|시간|시|분|초|개|건|원|명|회|차|배|%|만|억|번(?![길지])|부|줄|칸|통|위|정거장|가지|단계|쪽|페이지|곳|박스)");

    // With a region word only a count written onto its number is one ("3000원", "30분"): a building or a place named after the address stands behind a blank.
    private static readonly Regex AttachedQuantity = new(
        @"\G(?:일|개월|년|월|시간|시|분|초|개|건|원|만원|억원|명|회|%|박스|줄|칸|통|정거장|가지|단계|쪽|페이지|곳)(?:[을를은는이가에씩만]|으로|로|간)?(?![가-힣])");

    // "주소" behind one of these is the address of something else.
    private static readonly HashSet<string> OtherAddresses = new(StringComparer.OrdinalIgnoreCase)
    {
        "이메일", "메일", "전자우편", "IP", "MAC", "웹", "홈페이지", "URL", "사이트", "링크", "지갑", "메모리", "서버", "네트워크", "블록체인", "원격", "도메인", "접속", "계정", "코인",
    };

    // Adverbs and instruments that end like a road name.
    private static readonly HashSet<string> NotRoads = new(StringComparer.Ordinal)
    {
        "서로", "새로", "바로", "따로", "주로", "별로", "실제로", "대로", "그대로", "순서대로", "마음대로", "때때로", "스스로", "함부로", "홀로", "진짜로", "정말로",
        "경로", "진로", "통로", "선로", "도로", "회로", "위로", "아래로", "뒤로", "전화로", "메일로", "택배로", "버스로", "문자로", "링크로", "지하철로", "도보로", "팩스로",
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

            bool region = value.Groups["province"].Success || value.Groups["district"].Length > 0 || value.Groups["town"].Length > 0
                || (value.Groups["road"].Success && UnspacedRegion.IsMatch(value.Groups["road"].Value));
            if ((value.Groups["lot"].Success || value.Groups["complex"].Success) && !region) continue;
            if (!value.Groups["complex"].Success && AttachedQuantity.IsMatch(text, value.Groups["core"].Index)) continue;
            if (value.Groups["road"] is { Success: true } road)
            {
                if (NotRoads.Contains(road.Value) || road.Value.EndsWith("으로", StringComparison.Ordinal)) continue;
                var number = value.Groups["number"];
                if (!region && Quantity.IsMatch(text, number.Index + number.Length)) continue;
            }

            var address = value.Groups["address"];
            results.Add(new DetectionCandidate(
                global::Privon.Detection.PiiType.Address,
                context.View.IndexMap.ToRawSpan(address.Index, address.Length),
                region ? RiskLevel.Level2 : RiskLevel.Level1,
                region ? DetectionConfidence.High : DetectionConfidence.Medium,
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
