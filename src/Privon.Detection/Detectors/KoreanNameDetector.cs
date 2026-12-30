using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Detection.Detectors;

/// <summary>
/// PRIVON 0.6.1 (B4) -- a Korean name that stands behind a label ("이름: …", "성함 …", "예약자: …"). There is no name authority and no language model: a name with no
/// label, or inside an ordinary sentence, is not read.
///
/// The value must look like a Korean name (a family name from a closed list and one to three syllables, or the spaced form "홍 길동"), end where the word ends (an
/// honorific or a copula may follow) and be neither a word of forms and interfaces nor the name of a department.
///
/// Level 2 (protected without asking): a person label and an explicit boundary (a separator, a tab, a line break, a bracket), or one of the labels that only ever
/// introduce a person followed by a blank and then nothing but the name on that side. Level 1 (the user is asked): the subject-particle sentence, a bare blank behind any
/// other label. "이름" behind another Korean word counts only when that word is a person ("고객 이름", not "파일 이름").
/// </summary>
public sealed class KoreanNameDetector : IDetector
{
    public string Name => "KoreanNameDetector";

    public PiiType PiiType => global::Privon.Detection.PiiType.Name;

    public DetectorId Id { get; } = DetectorId.Create("kr.name");

    public int ResolutionRank => 340;

    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private static readonly Regex Label = new(
        @"(?<strong>성[ ]?명|성함|고객[ ]?명|환자[ ]?명|학생[ ]?명|직원[ ]?명|회원[ ]?명|예금주(?:[ ]?명)?|수취인(?:[ ]?명)?|받는[ ]?(?:분|사람)|보내는[ ]?(?:분|사람)|수신인|발신인|" +
        @"신청인|신청자(?:[ ]?명)?|예약자(?:[ ]?명)?|담당자(?:[ ]?명)?|대표자(?:[ ]?명)?|계약자(?:[ ]?명)?|피보험자|보호자(?:[ ]?명)?|주문자(?:[ ]?명)?|작성자(?:[ ]?명)?)|(?<generic>이름)",
        RegexOptions.Compiled);

    // After the label: an optional short remark in parentheses, then ONE of an explicit boundary, the subject particle, or a bare blank.
    private static readonly Regex Explicit = new(
        @"\G(?:[ ]?\([^()\r\n]{1,10}\))?[ \t]{0,6}(?:[:：=|,、\t\]\)】〉>]|\r?\n)[ \t]{0,6}(?:\r?\n[ \t]{0,6})?(?:\|[ \t]{0,6})?[「\[]?",
        RegexOptions.Compiled);

    private static readonly Regex Particle = new(@"\G(?:은|는)[ \t]{1,3}", RegexOptions.Compiled);

    private static readonly Regex Blank = new(@"\G[ \t]{1,3}", RegexOptions.Compiled);

    private const string FamilyName = "[김이박최정강조윤장임한오서신권황안송전홍유류고문양손배백허남심노하곽성차주우구민나진지엄채원천방공현함변염여추도소석선설마길연위표]";
    private const string CompoundFamilyName = "(?:남궁|황보|제갈|선우|사공|서문|독고|동방)";

    // What may stand right after the name inside the same word.
    private const string AfterName = @"(?=(?:님|씨|입니다|이에요|예요|이며|이고|이라고|이라|이야)?(?![가-힣]))";

    private static readonly Regex Value = new(
        @"\G(?<name>(?:" + CompoundFamilyName + @"[ ]?[가-힣]{1,2}?|" + FamilyName + @"[ ][가-힣]{2}|" + FamilyName + @"[가-힣]{1,3}?))" + AfterName,
        RegexOptions.Compiled);

    // Behind a bare blank the name must be all that is there on that side: the end of the line, punctuation, a number.
    private static readonly Regex NothingElse = new(@"\G(?:님|씨)?[ \t]{0,3}(?=$|[\r\n.,;/|()\[\]0-9+·\-])", RegexOptions.Compiled);

    private static readonly HashSet<string> LabelsTrustedWithABlank = new(StringComparer.Ordinal)
    {
        "성명", "성함", "예약자", "예약자명", "수취인", "수취인명", "예금주", "예금주명", "고객명", "환자명", "받는분", "받는사람", "보내는분", "보내는사람",
    };

    // The words before "이름" that make it a person's name.
    private static readonly HashSet<string> Persons = new(StringComparer.Ordinal)
    {
        "제", "내", "저", "저의", "나의", "본인", "당신", "고객", "고객님", "환자", "아이", "아동", "자녀", "학생", "보호자", "신청인", "신청자", "예약자", "담당자", "대표", "대표자",
        "수취인", "예금주", "주문자", "회원", "가족", "배우자", "남편", "아내", "부모", "아버지", "어머니", "직원", "팀원", "작성자", "참석자", "발신인", "수신인", "선생님", "분", "사람",
        "한글",
    };

    // Words of forms, interfaces and ordinary writing that begin like a family name. A closed list, not a dictionary.
    private static readonly HashSet<string> NotNames = new(StringComparer.Ordinal)
    {
        "이메일", "이름", "이상", "이하", "이전", "이번", "이용", "이력", "이동", "이유", "이후", "이사람", "정보", "정상", "정리", "정산", "전화", "전체", "전부", "전달",
        "안내", "안녕", "지원", "지정", "지급", "신청", "신규", "신분", "성명", "성함", "성별", "서명", "서명란", "서류", "서비스", "서울", "주소", "주문", "주민", "주의",
        "연락", "연결", "연령", "장소", "장애", "장비", "오류", "오늘", "오전", "오후", "현재", "현황", "고객", "고유", "공란", "공개", "공통", "선택", "설명", "설정",
        "상세", "상품", "상태", "소속", "소개", "방문", "방법", "배송", "배우자", "백업", "남자", "남성", "남편", "여부", "여자", "여성", "유효", "유의", "유선", "원본",
        "원래", "원함", "원화", "문의", "문자", "문서", "심사", "송금", "송장", "구분", "구매", "차량", "차단", "한글", "한국", "한자", "조회", "조건", "임시", "임원",
        "임직원", "양식", "양호", "표시", "선생님", "도로", "도착", "마감", "마지막", "변경", "추가", "추후", "함께", "노선", "나이", "노트", "채널", "채용", "손님",
        "손해", "허가", "강조", "강의", "우편", "우선", "진행", "진료", "진단",
        "조사", "조치", "조정", "정책", "정도", "정의", "정확", "원인", "원칙", "유형", "유지", "장치", "전용", "전략", "전환", "연동", "성공", "성능", "신뢰", "신고",
        "한계", "한번", "한쪽", "함수", "허용", "서버", "설치", "심각", "안정", "안전", "양쪽", "우회", "구조", "구현", "구성", "권장", "권한", "문제", "문장", "민감",
        "손실", "주요", "차이", "차례", "추천", "노력", "하위", "현행", "지속", "지난", "최초",
        // column headings that stand next to "이름" in a form or a table
        "연락처", "신청일", "작성일", "방문일", "주문일", "배송일", "마감일", "지급일", "변경일", "성적", "전공", "지역", "현장", "구역", "신장", "나라", "이수", "심사일", "주차",
    };

    private static readonly HashSet<string> NotGivenNames = new(StringComparer.Ordinal)
    {
        "사람", "주소", "번호", "정보", "부분", "내용", "이상", "이하", "분들", "사항", "서류", "번째", "없음", "미정",
    };

    // A department or company ("인사팀"), or the heading of a column ("전화번호"): no name ends like these.
    private static readonly string[] NotNameEndings =
    [
        "팀", "부", "실", "과", "점", "센터", "본부", "회사", "은행", "상사", "상회", "공사",
        "번호", "주소", "일자", "날짜", "정보", "내용", "사항", "금액", "코드", "안내", "설정", "현황", "목록", "서류", "방법", "여부", "구분",
    ];

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string text = context.View.Text;
        var results = new List<DetectionCandidate>();
        int resume = 0;

        foreach (Match label in Label.Matches(text))
        {
            if (label.Index < resume) continue;

            bool generic = label.Groups["generic"].Success;
            if (generic && !StandsForAPerson(text, label.Index)) continue;

            int after = label.Index + label.Length;
            string word = label.Value.Replace(" ", "", StringComparison.Ordinal);
            Match boundary;
            bool askOnly = false, bare = false;
            if ((boundary = Explicit.Match(text, after)).Success) { }
            else if ((boundary = Particle.Match(text, after)).Success) askOnly = true;
            else if ((boundary = Blank.Match(text, after)).Success)
            {
                bare = true;
                askOnly = !LabelsTrustedWithABlank.Contains(word);
            }
            else continue;

            var value = Value.Match(text, boundary.Index + boundary.Length);
            if (!value.Success) continue;

            var name = value.Groups["name"];
            if (bare && !NothingElse.IsMatch(text, name.Index + name.Length)) continue;

            string canonical = name.Value.Replace(" ", "", StringComparison.Ordinal);
            if (!LooksLikeAName(name.Value, canonical)) continue;

            results.Add(new DetectionCandidate(
                global::Privon.Detection.PiiType.Name,
                context.View.IndexMap.ToRawSpan(name.Index, name.Length),
                askOnly ? RiskLevel.Level1 : RiskLevel.Level2,
                askOnly ? DetectionConfidence.Medium : DetectionConfidence.High,
                new CanonicalValue(global::Privon.Detection.PiiType.Name, canonical),
                Name,
                DetectorId: Id,
                Evidence: ResolutionEvidence.C,
                ResolutionRank: ResolutionRank));
            resume = name.Index + name.Length;
        }

        return results;
    }

    private static bool StandsForAPerson(string text, int labelStart)
    {
        int end = labelStart;
        if (end > 0 && text[end - 1] == ' ') end--;
        int start = end;
        while (start > 0 && end - start < 8 && text[start - 1] is >= '가' and <= '힣') start--;
        return start == end || Persons.Contains(text[start..end]);
    }

    private static bool LooksLikeAName(string written, string joined)
    {
        if (NotNames.Contains(joined)) return false;
        if (written.Length > 2 && written[1] == ' ' && NotGivenNames.Contains(written[2..])) return false;
        foreach (var ending in NotNameEndings)
        {
            if (joined.Length > ending.Length + 1 && joined.EndsWith(ending, StringComparison.Ordinal)) return false;
        }

        return true;
    }
}
