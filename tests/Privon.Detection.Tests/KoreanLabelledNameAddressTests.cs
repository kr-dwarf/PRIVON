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
    [InlineData("| 이름 | 최지우 |", "최지우")]
    [InlineData("이름\t한지민", "한지민")]
    [InlineData("이름:\n김민준", "김민준")]
    [InlineData("성함 박준", "박준")]
    [InlineData("예약자 이하늘", "이하늘")]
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
    public void ANameBehindAClearLabelIsProtected(string text, string name) =>
        Assert.Equal([(name, RiskLevel.Level2)], Found(text, PiiType.Name));

    // Weaker evidence only asks: a bare "이름" with nothing but a blank, the subject-particle sentence, a label that is often a role.
    [Theory]
    [InlineData("이름 한지민", "한지민")]
    [InlineData("이름은 서지호입니다", "서지호")]
    [InlineData("성함은 박준이에요", "박준")]
    [InlineData("담당자 김하나", "김하나")]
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
    [InlineData("주소: 테헤란로 152", "테헤란로 152")]
    [InlineData("자택 주소: 대전 유성구 대학로 99 101동 1202호", "대전 유성구 대학로 99 101동 1202호")]
    [InlineData("회사 주소 : 인천광역시 연수구 센트럴로 123번길 45-6 3층", "인천광역시 연수구 센트럴로 123번길 45-6 3층")]
    [InlineData("| 주소 | 광주 북구 첨단과기로 123 |", "광주 북구 첨단과기로 123")]
    [InlineData("주소:\n제주특별자치도 제주시 첨단로 242", "제주특별자치도 제주시 첨단로 242")]
    [InlineData("주소는 세종특별자치시 한누리대로 2130 입니다", "세종특별자치시 한누리대로 2130")]
    [InlineData("소재지: 경북 포항시 남구 지곡로 80 연구동 2층", "경북 포항시 남구 지곡로 80")]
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
    public void OrdinaryTextIsNotAnAddress(string text) => Assert.Empty(Found(text, PiiType.Address));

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
    public void ALongRepetitionStaysFast(string unit)
    {
        var text = string.Concat(Enumerable.Repeat(unit, 200_000 / unit.Length));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Pipeline.Detect(text);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }
}
