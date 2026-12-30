using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.Detection.Tests;

// PRIVON 0.6.1 (B4, independent review B-1 and B-2). SYNTHETIC values only. Reading Korean labelled names and addresses, and reading past soft hyphens and word
// joiners, may only ADD: what the nine detectors of 0.6.0 find in a text is found again, unchanged.
public sealed class KoreanLabelledValuesOnlyAddTests
{
    private static readonly DetectionPipeline Shipped = DetectionPipeline.CreateDefault();

    // the nine detectors the default pipeline had before the two Korean ones
    private static readonly DetectionPipeline WithoutLabelled = new(
    [
        new PhoneDetector(), new EmailDetector(), new ResidentRegistrationNumberDetector(), new CardNumberDetector(), new BankAccountNumberDetector(),
        new SecretDetector(), new IpAddressDetector(), new MacAddressDetector(), new GpsCoordinateDetector(),
    ]);

    private static string Key(DetectionCandidate c) => $"{c.DetectorId.Value}|{c.PiiType}|{c.Span.Start}+{c.Span.Length}|{c.RiskLevel}|{c.Confidence}|{c.Canonical?.Value}";

    private static readonly string[] Prefixes =
    [
        "주소: 서울 강남구 역삼동 ", "주소: 서울 강남구 테헤란로 ", "주소: 테헤란로 ", "배송지 ", "주소: 서울 강남구 테헤란로 152 ", "주소: 서울 강남구 테헤란로 152, ",
        "주소: 서울 강남구 테헤란로 152 101동 ", "주소: 서울 강남구 역삼동 12-", "이름: ", "이름: 김하나 ", "예약자 이하늘 ",
    ];

    private static readonly string[] Values =
    [
        "010-1234-5678", "02-123-4567", "010 1234 5678", "+82-10-1234-5678", "192.168.0.1", "2001:db8::8a2e:370:7334", "37.5665, 126.9780", "37.5665,126.9780",
        "1002-123-456789", "110-123-456789", "4111 1111 1111 1111", "4111-1111-1111-1111", "900101-1234567", "kim@example.com", "api_key=SyntheticSecretValue123",
        "00:1A:2B:3C:4D:5E", "(010-1234-5678)", "(kim@example.com 담당)",
    ];

    [Fact]
    public void WhatTheOtherDetectorsFindIsNeverChangedByALabel()
    {
        var lost = new List<string>();
        foreach (var prefix in Prefixes)
        foreach (var value in Values)
        foreach (var text in new[] { prefix + value, prefix + value + " 앞", "sample " + prefix + value })
        {
            var found = Shipped.Detect(text).Candidates.Select(Key).ToHashSet(StringComparer.Ordinal);
            foreach (var expected in WithoutLabelled.Detect(text).Candidates.Select(Key))
            {
                if (!found.Contains(expected)) lost.Add($"{text} => {expected}");
            }
        }

        Assert.True(lost.Count == 0, string.Join("\n", lost.Take(20)));
    }

    [Fact]
    public void CandidatesNeverOverlap()
    {
        foreach (var prefix in Prefixes)
        foreach (var value in Values)
        {
            var spans = Shipped.Detect(prefix + value).Candidates.Select(c => c.Span).OrderBy(s => s.Start).ToList();
            for (int i = 1; i < spans.Count; i++) Assert.True(spans[i - 1].End <= spans[i].Start, prefix + value);
        }
    }

    // Removing the invisible character glues a digit or a letter to the value: the text as written has to keep its findings.
    [Theory]
    [InlineData("1\u00AD900101-1234567", PiiType.ResidentRegistrationNumber, "900101-1234567")]
    [InlineData("900101-1234567\u00AD1", PiiType.ResidentRegistrationNumber, "900101-1234567")]
    [InlineData("4111 1111 1111 1111\u00AD2", PiiType.CardNumber, "4111 1111 1111 1111")]
    [InlineData("1\u00AD4111111111111111", PiiType.CardNumber, "4111111111111111")]
    [InlineData("주문3\u00AD010-1234-5678", PiiType.Phone, "010-1234-5678")]
    [InlineData("12\u2060010-1234-5678", PiiType.Phone, "010-1234-5678")]
    public void AGluedReadingNeverLosesWhatTheWrittenTextShows(string text, PiiType type, string value)
    {
        var found = Assert.Single(Shipped.Detect(text).Candidates);
        Assert.Equal((type, value), (found.PiiType, text.Substring(found.Span.Start, found.Span.Length)));
    }

    [Theory]
    [InlineData("010-1234-5678\u00AD010-2222-3333", "010-1234-5678", "010-2222-3333")]
    [InlineData("kim@example.com\u00ADlee@example.com", "kim@example.com", "lee@example.com")]
    [InlineData("192.168.0.1\u00AD010-1234-5678", "192.168.0.1", "010-1234-5678")]
    public void TwoValuesJoinedByAnInvisibleCharacterAreBothKept(string text, string first, string second) =>
        Assert.Equal([first, second], Shipped.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(c => text.Substring(c.Span.Start, c.Span.Length)));
}
