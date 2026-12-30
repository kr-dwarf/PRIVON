using System.Text.RegularExpressions;
using Privon.Core;

namespace Privon.Detection.Detectors;

/// <summary>
/// PRIVON 0.6.1 (B4) -- a Korean name that stands behind a label ("이름: …", "성함 …", "예약자: …"). There is no name authority and no language model: a name with no
/// label, or inside an ordinary sentence, is not read.
///
/// The value must be shaped like a Korean name -- a family name from a closed list and one or two syllables ("홍 길동", "홍 길 동" as forms write it), or a two-syllable
/// family name and one or two -- once an honorific, a title, a copula or a particle behind it is set aside, and be neither a word of forms and interfaces nor the name
/// of a department.
///
/// Level 2 (rewritten without asking) only where the label hands over a value (':' or '=' or a bracketed label), or a person label is followed by the name and then
/// a phone number. Everything weaker is Level 1 (the user is asked): a blank, a tab, a table cell, a line break, the subject particle. A comma is no boundary.
/// "이름" behind another Korean word counts only when that word is a person ("고객 이름", not "파일 이름"). Behind a clear label further full names of the same
/// list ("김하나, 이영희") are read too.
/// </summary>
public sealed class KoreanNameDetector : IDetector
{
    public string Name => "KoreanNameDetector";

    public PiiType PiiType => global::Privon.Detection.PiiType.Name;

    public DetectorId Id { get; } = DetectorId.Create("kr.name");

    public int ResolutionRank => 340;

    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private static readonly Regex Label = new(
        @"(?<strong>성[ ]{0,6}명|성[ ]{0,6}함|피의자|피해자|고객[ ]?명|환자[ ]?명|학생[ ]?명|직원[ ]?명|회원[ ]?명|사용자[ ]?명|예금주(?:[ ]?명)?|수취인(?:[ ]?명)?|수령인|수령자|참석자|" +
        @"받는[ ]?(?:분|사람)|보내는[ ]?(?:분|사람)|수신인|발신인|신청인|신청자(?:[ ]?명)?|예약자(?:[ ]?명)?|담당자(?:[ ]?명)?|대표자(?:[ ]?명)?|계약자(?:[ ]?명)?|" +
        @"피보험자|보호자(?:[ ]?명)?|주문자(?:[ ]?명)?|작성자(?:[ ]?명)?)|(?<generic>이름)",
        RegexOptions.Compiled);

    // What may stand between a label and its separator: the closing quote of a data key, Markdown emphasis, a short remark in parentheses.
    private const string AfterLabel = @"\G(?:[""'”’]|\*{1,2}|_{1,2})?(?:[ ]?\([^()\r\n]{1,20}\))?";

    // And between the separator and the value: emphasis, then an opening quote or bracket.
    private const string BeforeValue = @"(?:\*{1,2}[ \t]{0,3})?[""'“‘「\[]?";

    // The mark of a list item ("- 김하나", "1) 김하나").
    private const string Bullet = @"(?:[-*•]|\d{1,2}[).])[ \t]{1,2}";

    private static readonly Regex Handed = new(
        AfterLabel + @"[ \t]{0,6}(?:[:：=](?:\*{1,2})?|[\]】〉])[ \t]{0,6}(?:\r?\n[ \t]{0,6})?(?:\|[ \t]{0,6})?(?:" + Bullet + ")?" + BeforeValue, RegexOptions.Compiled);

    private static readonly Regex Set = new(
        AfterLabel + @"[ \t]{0,6}(?:->|=>|[|\t\)>\-–—→]|\r?\n)[ \t]{0,6}(?:\|[ \t]{0,6})?" + BeforeValue, RegexOptions.Compiled);

    private static readonly Regex Particle = new(@"\G(?:은|는|이|가)[ \t]{1,3}" + BeforeValue, RegexOptions.Compiled);

    private static readonly Regex Blank = new(AfterLabel + @"[ \t]{1,3}" + BeforeValue, RegexOptions.Compiled);

    private const string FamilyNames = "김이박최정강조윤장임한오서신권황안송전홍유류고문양손배백허남심노하곽성차주우구민나진지엄채원천방공현함변염여추도소석선설마길연위표";

    private static readonly string[] CompoundFamilyNames = ["남궁", "황보", "제갈", "선우", "사공", "서문", "독고", "동방"];

    // The value as written: spaced the way forms space a name, or one unbroken word that may carry an honorific or a particle.
    private static readonly Regex Value = new(
        @"\G(?:(?<spaced>(?<compound>남궁|황보|제갈|선우|사공|서문|독고|동방)[ ][가-힣]{1,2}|[" + FamilyNames + @"][ ][가-힣][ ][가-힣]|[" + FamilyNames + @"][ ](?<given>[가-힣]{2,6}))|(?<run>[가-힣]{2,12}))(?![가-힣])",
        RegexOptions.Compiled);

    private const string Title = @"(?:[ \t]?(?:님|씨|선생님|과장님?|부장님?|차장님?|대리님?|팀장님?|실장님?|주임님?|교수님?|대표님?))?";

    // Another item of the same list: the title or remark behind the one before, a separator (a comma, or a new line with the mark of a list item), a word, and then
    // another separator, a remark, a number or the end of the line.
    private static readonly Regex Next = new(
        @"\G" + Title + @"(?:[ ]?\([^()\r\n]{1,10}\))?(?:[ \t]{0,2}[,、·/][ \t]{0,2}|[ \t]{0,2}\r?\n[ \t]{0,4}" + Bullet + @")(?<run>[가-힣]{2,8})(?=" + Title +
        @"[ \t]{0,3}(?:$|[\r\n,、·/.()]|[0-9+]))", RegexOptions.Compiled);

    // Behind a bare blank the name must be all that is there on that side: the end of the line, punctuation, a number.
    private static readonly Regex NothingElse = new(
        @"\G[ \t]{0,3}(?:(?:님|씨|선생님|과장님?|부장님?|차장님?|대리님?|팀장님?|실장님?|주임님?|교수님?|대표님?)[ \t]{0,3})?(?=$|[\r\n.,;:/|()\[\]0-9+·\-""'”’*」]|(?:전화번호|전화|연락처|휴대전화|휴대폰|핸드폰|이메일)(?![가-힣]))",
        RegexOptions.Compiled);

    // The subject particle starts a sentence ("이름은 …"): it names somebody only when the sentence ends with the name ("…입니다", "…라고 합니다").
    private static readonly Regex SentenceEnds = new(
        @"\G[ \t]{0,3}(?:(?:합니다|해요|해)(?![가-힣])|(?=$|[\r\n.,;:!?~/|()\[\]0-9+·\-""'”’*」]))", RegexOptions.Compiled);

    // ... and a number that begins like a phone number turns a person label and a blank into a contact line.
    private static readonly Regex PhoneFollows = new(@"\G[ \t]{0,3}[(/,|\-]?[ \t]{0,2}(?:\+82|0\d)", RegexOptions.Compiled);

    private static readonly HashSet<string> LabelsOfAContactLine = new(StringComparer.Ordinal)
    {
        "성명", "성함", "예약자", "예약자명", "수취인", "수취인명", "수령인", "예금주", "예금주명", "고객명", "환자명", "받는분", "받는사람", "보내는분", "보내는사람", "신청인",
    };

    // The words before "이름" that make it a person's name.
    private static readonly HashSet<string> Persons = new(StringComparer.Ordinal)
    {
        "제", "내", "저", "저의", "나의", "본인", "본인의", "당신", "고객", "고객님", "고객님의", "회원님의", "귀하의", "환자", "아이", "아동", "자녀", "학생", "보호자", "보호자의",
        "신청인", "신청자", "예약자", "담당자", "대표", "대표자", "수취인", "수령인", "예금주", "주문자", "회원", "가족", "배우자", "남편", "아내", "부모", "아버지", "어머니",
        "직원", "팀원", "작성자", "참석자", "발신인", "수신인", "선생님", "분", "사람", "한글", "사용자", "어머님", "아버님", "부모님", "친구", "여자친구", "남자친구", "피해자", "피의자",
    };

    // Words of forms, interfaces, titles and ordinary writing that are shaped like a name. A closed list, not a dictionary.
    private static readonly HashSet<string> NotNames = new(StringComparer.Ordinal)
    {
        "이메일", "이름", "이상", "이하", "이전", "이번", "이번주", "이용", "이력", "이동", "이유", "이후", "이사", "이사람", "이렇게", "이상해", "이상적",
        "정보", "정상", "정상적", "정리", "정산", "정원", "정수형", "정지", "정책", "정도", "정의", "정확", "정가",
        "전화", "전체", "전부", "전달", "전원", "전직원", "전용", "전략", "전환", "전공", "전무", "전산실",
        "안내", "안녕", "안정", "안전", "지원", "지정", "지정중", "지급", "지금", "지점", "지역", "지속", "지난",
        "신청", "신청일", "신규", "신분", "신뢰", "신고", "신장",
        "성명", "성함", "성별", "성적", "성적표", "성공", "성능",
        "서명", "서명란", "서류", "서비스", "서울", "서버", "서기", "서무과",
        "주소", "주문", "주문일", "주민", "주의", "주요", "주임", "주차", "주무", "주세", "주차부",
        "연락", "연락처", "연결", "연령", "연동", "연구실", "장소", "장애", "장비", "장치", "장비과",
        "오류", "오늘", "오전", "오후", "오탐", "현재", "현황", "현장", "현행", "고객", "고유", "고문", "고양이",
        "공란", "공개", "공통", "선택", "선임", "선생", "설명", "설정", "설치",
        "상세", "상품", "상태", "소속", "소개", "방문", "방문자", "방문일", "방문수", "방법", "배송", "배송일", "배우자", "백업",
        "남자", "남성", "남편", "여부", "여자", "여성", "여러분", "유효", "유의", "유선", "유형", "유지",
        "원본", "원래", "원함", "원화", "원인", "원칙", "원장", "원산지", "원가",
        "문의", "문자", "문서", "문장", "문제", "문앞", "문자열", "심사", "심사일", "심각", "송금", "송장",
        "구분", "구매", "구매일", "구매부", "구역", "구조", "구현", "구성", "차량", "차단", "차이", "차례", "차장",
        "한글", "한국", "한자", "한계", "한번", "한쪽", "조회", "조회수", "조건", "조사", "조치", "조정", "조교", "조장",
        "임시", "임원", "임직원", "양식", "양호", "양쪽", "표시", "도로", "도착", "마감", "마감일", "마지막", "마케팅",
        "변경", "변경일", "추가", "추후", "추천", "함께", "함수", "노선", "나이", "나라", "나중", "나중에", "노트", "노력", "채널", "채용",
        "손님", "손해", "손실", "허가", "허용", "강조", "강의", "강사", "우편", "우선", "우회", "진행", "진료", "진료일", "진단", "진단명",
        "권장", "권한", "민감", "민원실", "하위", "박사", "석사", "위원", "교수", "행정실", "홍보실", "홍보부", "상담실", "정비실", "원무과", "위생과",
        "신입", "문앞에", "현관에", "우편함", "우리", "우리팀", "이용자", "방장", "공동", "강아지", "나비", "정하지", "최고",
        // states of work, kinds of employment, jobs, things and places that stand behind a label
        "배정중", "조율중", "진행중", "검토중", "확인중", "대기중", "협의중", "조정중", "선정중", "채용중", "모집중", "교육중", "휴가중", "출장중", "회의중", "작성중", "접수중",
        "처리중", "준비중", "논의중", "변경중", "이번달", "공석", "공백", "연차", "임시직", "정규직", "계약직", "파견직", "일반직", "별정직", "정직원", "연구원", "안내원", "조합원",
        "위원장", "이사장", "부원장", "변호사", "공무원", "여직원", "남직원", "하청", "하도급", "차기", "현직", "전직", "전임", "신임", "방문객", "배달원", "신청인", "문의자", "신고인",
        "서명인", "유가족", "한국인", "지원자", "선정자", "구매자", "전담자", "변수명", "함수명", "문서명", "노트북", "마우스", "서울역", "강남역", "구독자", "한글로", "정자로",
    };

    // A name does not end like this; behind a word of forms it is that word with a particle ("이전과").
    private const string ParticlesNoNameEndsIn = "과을를는로";

    private static readonly HashSet<string> NotGivenNames = new(StringComparer.Ordinal)
    {
        "사람", "주소", "번호", "정보", "부분", "내용", "이상", "이하", "분들", "사항", "서류", "번째", "없음", "미정",
        "회장", "사장", "팀장", "과장", "부장", "차장", "대리", "실장", "원장", "이사", "대표", "교수", "선생",
    };

    // A department or company, the heading of a column ("전화번호"), the end of a request ("남겨줘"): no name ends like these.
    private static readonly string[] NotNameEndings =
    [
        "팀", "센터", "본부", "회사", "은행", "상사", "상회", "공사", "부서",
        "번호", "주소", "일자", "날짜", "정보", "내용", "사항", "금액", "코드", "안내", "설정", "현황", "목록", "서류", "방법", "여부", "구분",
        "세요", "해요", "어요", "아요", "네요", "까요", "니다", "줘", "봇", "됨", "률",
    ];

    // What may stand behind a name inside the same word, longest first: copulas, honorifics, titles.
    private static readonly string[] Suffixes =
    [
        "선생님께", "선생님", "님께서", "회원님", "고객님", "교수님", "이에요", "입니다", "이라고", "라고", "주무관", "간호사", "에게서",
        "님께", "예요", "에요", "이야", "이며", "이고", "이라", "께서", "에게", "한테", "과장", "부장", "차장", "대리", "팀장", "실장", "주임", "사원", "선생", "교수",
        "박사", "원장", "대표", "이사", "사장", "기사", "학생", "환자", "고객", "회원", "께", "님", "씨",
    ];

    private const string Particles = "은는이가을를의도와과야";

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        string text = context.View.Text;
        var results = new List<DetectionCandidate>();
        int resume = 0;

        foreach (Match label in Label.Matches(text))
        {
            if (label.Index < resume) continue;
            if (label.Groups["generic"].Success && !StandsForAPerson(text, label.Index)) continue;

            int after = label.Index + label.Length;
            Match boundary;
            bool handed = false, bare = false, sentence = false;
            if ((boundary = Handed.Match(text, after)).Success) handed = true;
            else if ((boundary = Set.Match(text, after)).Success) { }
            else if ((boundary = Particle.Match(text, after)).Success) sentence = true;
            else if ((boundary = Blank.Match(text, after)).Success) bare = true;
            else continue;

            var value = Value.Match(text, boundary.Index + boundary.Length);
            if (!value.Success || !TryReadName(value, out int length, out string canonical)) continue;

            if (sentence && !SentenceEnds.IsMatch(text, value.Index + value.Length)) continue;

            bool protect = handed;
            if (bare)
            {
                // what follows the word as written (an honorific is part of it here)
                if (!NothingElse.IsMatch(text, value.Index + value.Length)) continue;
                protect = PhoneFollows.IsMatch(text, value.Index + value.Length)
                    && LabelsOfAContactLine.Contains(label.Value.Replace(" ", "", StringComparison.Ordinal));
            }

            results.Add(Candidate(context, value.Index, length, canonical, protect));
            resume = value.Index + length;
            if (!handed) continue;

            for (var next = Next.Match(text, value.Index + value.Length); next.Success; next = Next.Match(text, next.Index + next.Length))
            {
                var run = next.Groups["run"];
                int more = NameLength(run.Value);
                if (more < 3) continue;   // only full names: a two-syllable word behind a comma is too often an ordinary one, and is passed over
                results.Add(Candidate(context, run.Index, more, run.Value[..more], protect: true));
                resume = run.Index + more;
            }
        }

        return results;
    }

    private DetectionCandidate Candidate(DetectionContext context, int start, int length, string canonical, bool protect) => new(
        global::Privon.Detection.PiiType.Name,
        context.View.IndexMap.ToRawSpan(start, length),
        protect ? RiskLevel.Level2 : RiskLevel.Level1,
        protect ? DetectionConfidence.High : DetectionConfidence.Medium,
        new CanonicalValue(global::Privon.Detection.PiiType.Name, canonical),
        Name,
        DetectorId: Id,
        Evidence: ResolutionEvidence.C,
        ResolutionRank: ResolutionRank);

    // The name at the start of the value: how many characters of the value it covers, and the name written without blanks.
    private static bool TryReadName(Match value, out int length, out string canonical)
    {
        canonical = "";
        if (value.Groups["run"].Success)
        {
            string run = value.Groups["run"].Value;
            length = NameLength(run);
            if (length == 0) return false;
            canonical = run[..length];
            return true;
        }

        string written = value.Groups["spaced"].Value;
        if (value.Groups["given"] is { Success: true } given)
        {
            // "홍 길동님": the honorific is set aside as it is in an unbroken word
            int whole = NameLength(string.Concat(written.AsSpan(0, 1), given.Value));
            length = whole == 0 ? 0 : whole + 1;
            if (whole == 0 || NotGivenNames.Contains(given.Value)) return false;
            canonical = string.Concat(written.AsSpan(0, 1), given.Value.AsSpan(0, whole - 1));
            return true;
        }

        canonical = written.Replace(" ", "", StringComparison.Ordinal);   // "홍 길 동", "남궁 민수"
        length = written.Length;
        return LooksLikeAName(canonical);
    }

    // The length of the name at the start of one word, or 0: the word without what stands behind a name, the word itself, the word without one particle.
    private static int NameLength(string word)
    {
        if (NotNames.Contains(word)) return 0;   // "고양이" is not "고양" and a particle

        int stem = NameBeforeSuffixes(word, depth: 2);   // "김철수대리님", "김철수님입니다"
        if (stem > 0) return stem;
        if (stem < 0) return 0;   // "원장님": a word of forms with a title behind it
        if (word.Length > 1 && ParticlesNoNameEndsIn.Contains(word[^1], StringComparison.Ordinal) && NotNames.Contains(word[..^1])) return 0;

        if (LooksLikeAName(word)) return word.Length;
        return word.Length > 1 && Particles.Contains(word[^1], StringComparison.Ordinal) && LooksLikeAName(word[..^1]) ? word.Length - 1 : 0;
    }

    private static int NameBeforeSuffixes(string word, int depth)
    {
        foreach (var suffix in Suffixes)
        {
            if (word.Length <= suffix.Length || !word.EndsWith(suffix, StringComparison.Ordinal)) continue;
            string rest = word[..^suffix.Length];
            if (NotNames.Contains(rest)) return -1;
            if (LooksLikeAName(rest)) return rest.Length;
            if (depth > 1 && NameBeforeSuffixes(rest, depth - 1) is var deeper and not 0) return deeper;
        }

        return 0;
    }

    private static bool LooksLikeAName(string word)
    {
        bool shaped = CompoundFamilyNames.Any(family => word.StartsWith(family, StringComparison.Ordinal))
            ? word.Length is 3 or 4
            : word.Length is 2 or 3 && FamilyNames.Contains(word[0], StringComparison.Ordinal);
        if (!shaped || NotNames.Contains(word)) return false;

        foreach (var ending in NotNameEndings)
        {
            if (word.Length > ending.Length && word.EndsWith(ending, StringComparison.Ordinal)) return false;
        }

        return true;
    }

    private static bool StandsForAPerson(string text, int labelStart)
    {
        int end = labelStart;
        if (end > 0 && text[end - 1] == ' ') end--;
        int start = end;
        while (start > 0 && end - start < 8 && text[start - 1] is >= '가' and <= '힣') start--;
        return start == end || Persons.Contains(text[start..end]);
    }
}
