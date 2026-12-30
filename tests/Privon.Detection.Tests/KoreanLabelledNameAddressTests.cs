using Privon.Core;
using Privon.Detection;

namespace Privon.Detection.Tests;

// PRIVON 0.6.1 (B4, K-1). Korean names and addresses that stand behind a label. SYNTHETIC values only. The expected values were fixed before the detectors
// existed. A name or an address with no label, and a name inside a sentence, are not read: that needs a language model, which this product does not ship.
public sealed class KoreanLabelledNameAddressTests
{
    private static readonly DetectionPipeline Pipeline = DetectionPipeline.CreateDefault();

    private static List<(string Value, RiskLevel Level)> Found(string text, PiiType type) =>
        Pipeline.Detect(text).Candidates.Where(c => c.PiiType == type).OrderBy(c => c.Span.Start)
            .Select(c => (text.Substring(c.Span.Start, c.Span.Length), c.RiskLevel)).ToList();

    // ---------------------------------------------------------------------------------------------------------------------- names

    [Theory]
    [InlineData("이름: 김하나", "김하나")]
    [InlineData("이름：김하나", "김하나")]
    [InlineData("이름=김하나", "김하나")]
    [InlineData("성명 : 홍길동입니다", "홍길동")]
    [InlineData("[성함] 정다은님", "정다은")]
    [InlineData("【이름】최지우 씨", "최지우")]
    [InlineData("이름:\n김민준", "김민준")]
    [InlineData("성명 홍길동 010-0000-1111", "홍길동")]
    [InlineData("담당자: 남궁민수 (개발)", "남궁민수")]
    [InlineData("예금주: 홍 길동", "홍 길동")]
    [InlineData("예금주명: 윤서연", "윤서연")]
    [InlineData("보호자 성명: 강민호", "강민호")]
    [InlineData("제 이름: 조은비", "조은비")]
    [InlineData("고객 이름: 서지훈", "서지훈")]
    [InlineData("받는 분: 오세훈, 연락처 010-0000-2222", "오세훈")]
    [InlineData("- 신청인: 임수정.", "임수정")]
    [InlineData("환자명:유재석(남)", "유재석")]
    [InlineData("성명 : 홍 길 동", "홍 길 동")]
    [InlineData("성  명: 홍길동", "홍길동")]
    [InlineData("\"이름\": \"김철수\"", "김철수")]
    [InlineData("**이름**: 김철수", "김철수")]
    [InlineData("**이름:** 김철수", "김철수")]
    [InlineData("이름: \"김철수\"", "김철수")]
    [InlineData("받는 분: 김철수님께", "김철수")]
    [InlineData("담당자: 김철수과장", "김철수")]
    [InlineData("수령인: 김철수", "김철수")]
    [InlineData("사용자 이름: 김철수", "김철수")]
    [InlineData("고객님의 이름: 김철수", "김철수")]
    [InlineData("이름: 김은실", "김은실")]
    [InlineData("이름: 이영실", "이영실")]
    [InlineData("성명: 장영실", "장영실")]
    [InlineData("이름: 김지은", "김지은")]
    [InlineData("이름: 김철수는 휴가", "김철수")]
    [InlineData("이름: 김철수가", "김철수")]
    [InlineData("담당자: 김철수, 지금 바로", "김철수")]
    [InlineData("성    명 : 홍길동", "홍길동")]
    [InlineData("담당자: 김철수님입니다", "김철수")]
    [InlineData("담당자: 김철수대리님", "김철수")]
    [InlineData("이름(한글 / 영문 표기 병기): 김철수", "김철수")]
    [InlineData("어머님 이름: 김철수", "김철수")]
    [InlineData("피해자 이름: 김철수", "김철수")]
    public void ANameBehindAClearLabelIsProtected(string text, string name) =>
        Assert.Equal([(name, RiskLevel.Level2)], Found(text, PiiType.Name));

    // Weaker evidence only asks: a bare "이름" with nothing but a blank, the subject-particle sentence, a label that is often a role.
    [Theory]
    [InlineData("이름 한지민", "한지민")]
    [InlineData("이름은 서지호입니다", "서지호")]
    [InlineData("성함은 박준이에요", "박준")]
    [InlineData("담당자 김하나", "김하나")]
    [InlineData("성함 박준", "박준")]
    [InlineData("예약자 이하늘", "이하늘")]
    [InlineData("| 이름 | 최지우 |", "최지우")]
    [InlineData("이름\t한지민", "한지민")]
    [InlineData("이름\n김민준", "김민준")]
    [InlineData("이름은 김철수에요", "김철수")]
    [InlineData("이름이 김철수입니다", "김철수")]
    [InlineData("내 이름은 김철수야", "김철수")]
    [InlineData("제 이름은 김철수라고 합니다", "김철수")]
    [InlineData("담당자 김철수 과장", "김철수")]
    [InlineData("이름 - 김철수", "김철수")]
    [InlineData("이름 → 김철수", "김철수")]
    public void ANameBehindAWeakLabelIsAskedAbout(string text, string name) =>
        Assert.Equal([(name, RiskLevel.Level1)], Found(text, PiiType.Name));

    [Theory]
    [InlineData("이름: 미정")]
    [InlineData("이름: 없음")]
    [InlineData("이름: 익명")]
    [InlineData("이름을 입력하세요")]
    [InlineData("이름: 이메일")]
    [InlineData("이름 변경 방법")]
    [InlineData("파일 이름: report.docx")]
    [InlineData("파일 이름: 정산서")]
    [InlineData("상품 이름: 진라면")]
    [InlineData("프로젝트 이름: 정산 시스템")]
    [InlineData("서버이름: 백업")]
    [InlineData("성함 확인 부탁드립니다")]
    [InlineData("예약자 정보")]
    [InlineData("수취인 안내")]
    [InlineData("대표자 인사말")]
    [InlineData("담당자: 인사팀")]
    [InlineData("담당자: 정보보안팀")]
    [InlineData("작성자: 관리자")]
    [InlineData("고객명: 고객")]
    [InlineData("성명: (서명)")]
    [InlineData("| 이름 | 전화번호 | 주소 |")]
    [InlineData("| 성명 | 성별 |")]
    [InlineData("오늘 회의에서 김 대리가 발표했습니다")]
    [InlineData("김하나 고객님, 안녕하세요")]
    [InlineData("성함 주세요")]
    [InlineData("예약자 성함 주세요.")]
    [InlineData("성함 남겨줘")]
    [InlineData("담당자: 이번주")]
    [InlineData("담당자: 추후지정")]
    [InlineData("담당자: 지정중")]
    [InlineData("담당자: 전원")]
    [InlineData("담당자, 지금")]
    [InlineData("받는 분: 문앞")]
    [InlineData("받는 사람: 나중에")]
    [InlineData("수신인: 여러분")]
    [InlineData("수신인: 전직원")]
    [InlineData("담당자: 차장")]
    [InlineData("담당자: 이사")]
    [InlineData("담당자: 주임")]
    [InlineData("담당자: 원장")]
    [InlineData("담당자: 선임")]
    [InlineData("작성자\t조회수")]
    [InlineData("고객명\t구매일")]
    [InlineData("성명\t소속부서")]
    [InlineData("담당자\t진행상태")]
    [InlineData("담당자\t우선순위")]
    [InlineData("환자명, 진단명, 진료일")]
    [InlineData("예약자, 방문자")]
    [InlineData("학생명\t성적표")]
    [InlineData("고객명|유입경로")]
    [InlineData("이름: 문자열")]
    [InlineData("이름: 정수형")]
    [InlineData("이름: 고양이")]
    [InlineData("이름: 강아지")]
    [InlineData("담당자: 신입사원")]
    [InlineData("받는 분: 문앞에")]
    [InlineData("보내는 사람: 우리")]
    [InlineData("작성자: 노션봇")]
    [InlineData("작성자: 이용자")]
    [InlineData("대표자: 변경됨")]
    [InlineData("이름이 이미 있으면 중단")]
    [InlineData("이름은 정말 예쁘다")]
    [InlineData("이름은 서로 다릅니다")]
    [InlineData("대표자: 공동대표")]
    [InlineData("담당자\t진행률")]
    [InlineData("| ① 이름 | 조사(`van der`) 목록 |")]
    [InlineData("이름: 원인 미정")]
    [InlineData("| 이름 | 연락처 | 신청일 |")]
    [InlineData("| 성명 | 신청일 |")]
    [InlineData("이름\n연락처\n주문일")]
    public void OrdinaryWordsAreNotNames(string text) => Assert.Empty(Found(text, PiiType.Name));

    // ---------------------------------------------------------------------------------------------------------------------- addresses

    [Theory]
    [InlineData("주소: 서울특별시 강남구 테헤란로 123", "서울특별시 강남구 테헤란로 123")]
    [InlineData("주소: 서울시 마포구 월드컵북로 396, 5층", "서울시 마포구 월드컵북로 396, 5층")]
    [InlineData("배송지 경기도 성남시 분당구 판교역로 166", "경기도 성남시 분당구 판교역로 166")]
    [InlineData("주소: 서울 종로구 청운동 1-2번지", "서울 종로구 청운동 1-2번지")]
    [InlineData("주소: (06236) 서울 강남구 테헤란로 152 (역삼동)", "(06236) 서울 강남구 테헤란로 152 (역삼동)")]
    [InlineData("거주지: 부산광역시 해운대구 우동 1411", "부산광역시 해운대구 우동 1411")]
    [InlineData("자택 주소: 대전 유성구 대학로 99 101동 1202호", "대전 유성구 대학로 99 101동 1202호")]
    [InlineData("회사 주소 : 인천광역시 연수구 센트럴로 123번길 45-6 3층", "인천광역시 연수구 센트럴로 123번길 45-6 3층")]
    [InlineData("| 주소 | 광주 북구 첨단과기로 123 |", "광주 북구 첨단과기로 123")]
    [InlineData("주소:\n제주특별자치도 제주시 첨단로 242", "제주특별자치도 제주시 첨단로 242")]
    [InlineData("주소는 세종특별자치시 한누리대로 2130 입니다", "세종특별자치시 한누리대로 2130")]
    [InlineData("소재지: 경북 포항시 남구 지곡로 80 연구동 2층", "경북 포항시 남구 지곡로 80 연구동 2층")]
    [InlineData("주소: (우)06236 서울 강남구 테헤란로 152", "(우)06236 서울 강남구 테헤란로 152")]
    [InlineData("배송지: [06236] 서울 강남구 테헤란로 152", "[06236] 서울 강남구 테헤란로 152")]
    [InlineData("주소: 06236, 서울 강남구 테헤란로 152", "06236, 서울 강남구 테헤란로 152")]
    [InlineData("주소: 대한민국 서울 강남구 테헤란로 152", "대한민국 서울 강남구 테헤란로 152")]
    [InlineData("주소가 서울 강남구 테헤란로 152", "서울 강남구 테헤란로 152")]
    [InlineData("\"주소\": \"서울 강남구 테헤란로 152\"", "서울 강남구 테헤란로 152")]
    [InlineData("**주소:** 서울 강남구 테헤란로 152", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 송파구 올림픽로 300 롯데캐슬 101동 1203호", "서울 송파구 올림픽로 300 롯데캐슬 101동 1203호")]
    [InlineData("주소: 서울 송파구 올림픽로 300, 101-1203", "서울 송파구 올림픽로 300, 101-1203")]
    [InlineData("주소: 서울 송파구 올림픽로 300 A동 302호", "서울 송파구 올림픽로 300 A동 302호")]
    [InlineData("주소: 서울 송파구 올림픽로 300 B102호", "서울 송파구 올림픽로 300 B102호")]
    [InlineData("주소: 서울 송파구 올림픽로 300 (잠실동) 101동 1203호", "서울 송파구 올림픽로 300 (잠실동) 101동 1203호")]
    [InlineData("주소: 서울 중구 을지로3가 12-3", "서울 중구 을지로3가 12-3")]
    [InlineData("주소: 서울 종로구 종로1가 24", "서울 종로구 종로1가 24")]
    [InlineData("주소: 서울 관악구 신림로 12가길 34", "서울 관악구 신림로 12가길 34")]
    [InlineData("주소: 경기도 성남시 분당구 정자동 한솔마을 101동 1203호", "경기도 성남시 분당구 정자동 한솔마을 101동 1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152 2020-12-30", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 강남구 테헤란로 152 1588-1234", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 중구 충무로 2가 50-6", "서울 중구 충무로 2가 50-6")]
    [InlineData("주소: 우)06236 서울 강남구 테헤란로 152", "우)06236 서울 강남구 테헤란로 152")]
    [InlineData("주소: 06236\n서울 강남구 테헤란로 152", "06236\n서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울, 강남구, 테헤란로 152", "서울, 강남구, 테헤란로 152")]
    [InlineData("주소: 서울특별시강남구테헤란로123", "서울특별시강남구테헤란로123")]
    [InlineData("주소 - 서울 강남구 테헤란로 152", "서울 강남구 테헤란로 152")]
    public void AnAddressBehindALabelIsProtected(string text, string address) =>
        Assert.Equal([(address, RiskLevel.Level2)], Found(text, PiiType.Address));

    [Theory]
    [InlineData("주소 변경 안내")]
    [InlineData("주소: 추후 안내 예정")]
    [InlineData("주소: 앞으로 3일 이내 알려 드립니다")]
    [InlineData("주소: 순서대로 2개를 적으세요")]
    [InlineData("주소록 3개")]
    [InlineData("주소: 서울")]
    [InlineData("주소: 강남구")]
    [InlineData("이메일 주소: kim@example.com")]
    [InlineData("IP 주소: 192.168.0.1")]
    [InlineData("MAC 주소: 00:1A:2B:3C:4D:5E")]
    [InlineData("홈페이지 주소: https://example.com/route/12")]
    [InlineData("메모리 주소 0x7ffe1234")]
    [InlineData("지갑 주소: 새로 발급 2건")]
    [InlineData("서울특별시 강남구 테헤란로 123 앞에서 만나요")]
    [InlineData("주소, 전화로 2번")]
    [InlineData("주소는 메일로 2")]
    [InlineData("배송지 택배로 3")]
    [InlineData("주소, 문자로 2부")]
    [InlineData("주소: 아래로 1줄")]
    [InlineData("주소 위로 2칸")]
    [InlineData("거주지 버스로 3정거장")]
    [InlineData("주소: 링크로 1")]
    [InlineData("주소: 경로 3")]
    [InlineData("주소: 진로 2")]
    public void OrdinaryTextIsNotAnAddress(string text) => Assert.Empty(Found(text, PiiType.Address));

    // a contact line: the phone number after the house number is not part of it and does not stop the address being read
    [Theory]
    [InlineData("주소: 서울 강남구 테헤란로 152 010-1234-5678", "서울 강남구 테헤란로 152", "010-1234-5678")]
    [InlineData("배송지 경기 성남시 분당구 판교역로 166 02 123 4567", "경기 성남시 분당구 판교역로 166", "02 123 4567")]
    [InlineData("주소: 부산 해운대구 우동 1411 +82-10-1234-5678", "부산 해운대구 우동 1411", "+82-10-1234-5678")]
    public void APhoneNumberAfterTheHouseNumberLeavesBothRead(string text, string address, string phone)
    {
        Assert.Equal([(address, RiskLevel.Level2)], Found(text, PiiType.Address));
        Assert.Contains(Found(text, PiiType.Phone), f => phone.EndsWith(f.Value, StringComparison.Ordinal));
    }

    // a road and number with no province, city or district word is also how ordinary sentences end: asked, not rewritten
    [Theory]
    [InlineData("주소: 테헤란로 152", "테헤란로 152")]
    [InlineData("배송지 판교역로 166 3층", "판교역로 166 3층")]
    public void ARoadWithNoRegionIsAskedAbout(string text, string address) =>
        Assert.Equal([(address, RiskLevel.Level1)], Found(text, PiiType.Address));

    // further full names of the same list are read behind a clear label
    [Theory]
    [InlineData("이름: 김철수, 이영희, 박민수", "김철수,이영희,박민수")]
    [InlineData("참석자: 김하나, 이영희님", "김하나,이영희")]
    [InlineData("담당자: 김철수·박영수", "김철수,박영수")]
    public void TheOtherNamesOfAListAreReadToo(string text, string names) =>
        Assert.Equal(names.Split(','), Found(text, PiiType.Name).Select(f => f.Value));

    // ---------------------------------------------------------------------------------------------------------------------- 0.6.1 re-review

    // a status, a job, a thing or a place behind a label is not a person, and a title with "님" behind it is still a title
    [Theory]
    [InlineData("담당자: 배정중")]
    [InlineData("담당자: 조율중")]
    [InlineData("담당자: 이번달")]
    [InlineData("담당자: 공석")]
    [InlineData("담당자: 연차")]
    [InlineData("담당자: 임시직")]
    [InlineData("담당자: 정규직")]
    [InlineData("담당자: 이전과 동일")]
    [InlineData("담당자: 변호사")]
    [InlineData("담당자: 공무원")]
    [InlineData("담당자: 여직원")]
    [InlineData("담당자: 하청")]
    [InlineData("대표자: 차기 회장")]
    [InlineData("대표자: 현 회장")]
    [InlineData("담당자: 원장님")]
    [InlineData("담당자: 차장님")]
    [InlineData("담당자: 이사님")]
    [InlineData("담당자: 고객님")]
    [InlineData("이름: 변수명")]
    [InlineData("이름: 함수명")]
    [InlineData("이름: 문서명")]
    [InlineData("이름: 노트북")]
    [InlineData("이름: 마우스")]
    [InlineData("이름: 서울역")]
    [InlineData("이름: 강남역")]
    [InlineData("이름: 구독자")]
    [InlineData("이름: 한글로 기재")]
    [InlineData("이름: 정자로 기재")]
    [InlineData("담당자: 진행중")]
    [InlineData("담당자: 검토중")]
    public void WordsOfWorkAreNotNames(string text) => Assert.Empty(Found(text, PiiType.Name));

    [Theory]
    [InlineData("이름: 김대중", "김대중")]
    [InlineData("담당자: 김영자", "김영자")]
    [InlineData("이름: 이상은", "이상은")]
    [InlineData("이름: 이지은", "이지은")]
    [InlineData("이름: 남궁 민수", "남궁 민수")]
    public void NamesThatLookLikeThoseWordsAreStillRead(string text, string name) => Assert.Equal([(name, RiskLevel.Level2)], Found(text, PiiType.Name));

    // a count is not a house number, with or without a region word
    [Theory]
    [InlineData("배송지: 부산 창고로 10박스")]
    [InlineData("배송지: 제주 추가로 3000원")]
    [InlineData("배송지: 경기 별도로 3일")]
    [InlineData("배송지 서울 본사로 3박스")]
    [InlineData("주소: 서울 이동 30분")]
    [InlineData("주소: 서울 정리 2건")]
    [InlineData("주소: 서울 활동 2년")]
    public void ACountBehindARegionWordIsNotAnAddress(string text) => Assert.Empty(Found(text, PiiType.Address));

    [Theory]
    [InlineData("주소: 서울 강남구 테헤란로 152 1203호입니다", "서울 강남구 테헤란로 152 1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152 1203호로 보내주세요", "서울 강남구 테헤란로 152 1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152 제101동 제1203호", "서울 강남구 테헤란로 152 제101동 제1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152 101-1203", "서울 강남구 테헤란로 152 101-1203")]
    [InlineData("주소: 서울 강남구 테헤란로 152 101동 1203", "서울 강남구 테헤란로 152 101동 1203")]
    [InlineData("주소: 서울 강남구 테헤란로 152\n101동 1203호", "서울 강남구 테헤란로 152\n101동 1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152. 101동 1203호", "서울 강남구 테헤란로 152. 101동 1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152/101동 1203호", "서울 강남구 테헤란로 152/101동 1203호")]
    [InlineData("주소: 서울 강남구 역삼동 래미안아파트 101-1203", "서울 강남구 역삼동 래미안아파트 101-1203")]
    [InlineData("주소: 서울 강남구 래미안 101동 1203호", "서울 강남구 래미안 101동 1203호")]
    [InlineData("주소: 서울 강남구 테헤란로 152 일대", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 강남구 테헤란로 152 시청 앞", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 강남구 테헤란로 152 개나리아파트 101동 1203호", "서울 강남구 테헤란로 152 개나리아파트 101동 1203호")]
    public void TheBuildingAndUnitPartsAreRead(string text, string address) => Assert.Equal([(address, RiskLevel.Level2)], Found(text, PiiType.Address));

    // words between the address and a unit that a sentence goes on from are the sentence, not the address
    [Theory]
    [InlineData("주소: 서울 강남구 테헤란로 152 내일 오후 3층에서 만나요", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 강남구 테헤란로 152 오전 2층으로 오세요", "서울 강남구 테헤란로 152")]
    [InlineData("주소: 서울 강남구 테헤란로 152 래미안아파트 101동 1203호입니다", "서울 강남구 테헤란로 152 래미안아파트 101동 1203호")]
    public void ASentenceAfterTheAddressStays(string text, string address) =>
        Assert.Equal([(address, RiskLevel.Level2)], Found(text, PiiType.Address));

    [Theory]
    [InlineData("참석자: 김철수, 허준, 박민수", "김철수,박민수")]
    [InlineData("참석자: 김철수, 왕지혜, 박민수", "김철수,박민수")]
    [InlineData("참석자: 김철수, 이영희 대리", "김철수,이영희")]
    [InlineData("참석자: 김철수(팀장), 이영희(대리)", "김철수,이영희")]
    [InlineData("참석자:\n- 김철수\n- 이영희", "김철수,이영희")]
    [InlineData("참석자: 1) 김철수", "김철수")]
    [InlineData("이름: 김철수\n서울역", "김철수")]
    public void AListIsReadPastAShortNameATitleOrABullet(string text, string expected) =>
        Assert.Equal(expected.Split(','), Found(text, PiiType.Name).Select(f => f.Value));

    [Fact]
    public void ANameBeforeTheWordForAPhoneNumberIsAsked() =>
        Assert.Equal([("이영희", RiskLevel.Level1)], Found("성함 이영희 전화 010-1234-5678", PiiType.Name));

    // ---------------------------------------------------------------------------------------------------------------------- with the other values

    [Fact]
    public void ANameEndsBeforeThePhoneNumberAndTheAddressAfterIt()
    {
        const string text = "예약자: 이하늘 010-0000-1111\n주소: 서울특별시 중구 세종대로 110 전화 02-000-0000";

        Assert.Equal([("이하늘", RiskLevel.Level2)], Found(text, PiiType.Name));
        Assert.Equal([("서울특별시 중구 세종대로 110", RiskLevel.Level2)], Found(text, PiiType.Address));
        Assert.Equal(["010-0000-1111", "02-000-0000"], Found(text, PiiType.Phone).Select(f => f.Value));
    }

    [Fact]
    public void ZeroWidthAndNoBreakCharactersDoNotHideALabelledValue()
    {
        Assert.Equal("김\u200B하나", Assert.Single(Found("이름: 김\u200B하나", PiiType.Name)).Value);
        Assert.Equal("서울\u00A0강남구\u00A0테헤란로\u00A0152", Assert.Single(Found("주소:\u00A0서울\u00A0강남구\u00A0테헤란로\u00A0152", PiiType.Address)).Value);
    }

    [Theory]
    [InlineData("가")]
    [InlineData("이름 ")]
    [InlineData("주소: 서울 ")]
    [InlineData("성명: 김")]
    [InlineData("참석자: 김철수, ")]
    [InlineData("참석자: 김\n- ")]
    [InlineData("주소: 서울 강남구 래미안 ")]
    [InlineData("주소: 서울 강남구 테헤란로 1 \n101동 ")]
    [InlineData("101동 ")]
    public void ALongRepetitionStaysFast(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 200_000 / unit.Length));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Pipeline.Detect(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }
}
