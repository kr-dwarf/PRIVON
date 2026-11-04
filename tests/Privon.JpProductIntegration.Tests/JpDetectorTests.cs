using Privon.Core;
using Privon.Detection;
using Privon.JpProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-WP01). Every value below is SYNTHETIC: the My Number comes from the published worked example of the check-digit
// rule, every other number is made up for the test and belongs to no one. Nothing here is a real person's identifier.
public sealed class JpDetectorTests
{
    private static IReadOnlyList<DetectionCandidate> Run(IDetector detector, string text) =>
        detector.Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    // Independent re-statement of the official rule (Soumu-sho rei 85, art. 5) so the test does not simply trust the product code.
    internal static string WithCheckDigit(string first11)
    {
        int sum = 0;
        for (int n = 1; n <= 11; n++)
        {
            int p = first11[11 - n] - '0';
            int q = n <= 6 ? n + 1 : n - 5;
            sum += p * q;
        }

        int rem = sum % 11;
        int check = rem <= 1 ? 0 : 11 - rem;
        return first11 + check;
    }

    // ---------------------------------------------------------------------------------------------------------------- My Number

    [Fact]
    public void MyNumber_published_worked_example_is_valid()
    {
        Assert.Equal("123456789018", WithCheckDigit("12345678901"));
        Assert.True(JpMyNumber.IsValid("123456789018"));
        Assert.False(JpMyNumber.IsValid("123456789019"));
        Assert.False(JpMyNumber.IsValid("12345678901"));
        Assert.False(JpMyNumber.IsValid("12345678901a"));
        Assert.False(JpMyNumber.IsValid(null));
    }

    [Theory]
    [InlineData("マイナンバー：123456789018", "123456789018")]
    [InlineData("マイナンバー: 123456789018", "123456789018")]
    [InlineData("個人番号 1234-5678-9018", "1234-5678-9018")]
    [InlineData("個人番号　1234 5678 9018", "1234 5678 9018")]
    [InlineData("私のマイナンバーは123456789018です", "123456789018")]
    [InlineData("My Number: 123456789018", "123456789018")]
    [InlineData("マイナンバーカード番号：123456789018", "123456789018")]
    public void MyNumber_labelled_valid_number_is_detected_as_level3(string text, string expectedSlice)
    {
        var found = Assert.Single(Run(new JpMyNumberCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.JpMyNumber, found.PiiType);
        Assert.Equal(RiskLevel.Level3, found.RiskLevel);
        Assert.Equal("jp.my_number", found.DetectorId.Value);
        Assert.Equal("123456789018", found.Canonical!.Value.Value);
        Assert.Equal(ResolutionEvidence.SC, found.Evidence);
    }

    [Fact]
    public void MyNumber_fullwidth_digits_are_found_and_the_span_covers_the_original_characters()
    {
        string text = "マイナンバー：１２３４５６７８９０１８";
        var found = Assert.Single(Run(new JpMyNumberCandidateDetector(), text));
        Assert.Equal("１２３４５６７８９０１８", Slice(text, found));
        Assert.Equal("123456789018", found.Canonical!.Value.Value);
    }

    [Theory]
    [InlineData("マイナンバー：123456789019")]      // check digit wrong
    [InlineData("123456789018")]                    // no label: a bare 12-digit run is NOT enough
    [InlineData("1234 5678 9018")]                  // no label, even in the card's grouping
    [InlineData("マイナンバー：1234567890180")]     // 13 digits
    [InlineData("マイナンバー：12345678901")]       // 11 digits
    [InlineData("マイナンバーとは12桁の番号です")]   // the label with no value
    [InlineData("注文番号：123456789018")]          // another label
    public void MyNumber_is_not_detected_without_label_or_valid_check_digit(string text) =>
        Assert.Empty(Run(new JpMyNumberCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- passport

    [Theory]
    [InlineData("旅券番号: TK1234567", "TK1234567", "TK1234567")]
    [InlineData("パスポート番号 mk7654321", "mk7654321", "MK7654321")]
    public void Passport_labelled_two_letters_seven_digits_is_detected(string text, string expectedSlice, string canonical)
    {
        var found = Assert.Single(Run(new JpPassportCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.JpPassport, found.PiiType);
        Assert.Equal(RiskLevel.Level3, found.RiskLevel);
        Assert.Equal("jp.passport", found.DetectorId.Value);
        Assert.Equal(canonical, found.Canonical!.Value.Value);
    }

    [Theory]
    [InlineData("TK1234567")]                 // no label
    [InlineData("旅券番号: TK12345678")]       // eight digits
    [InlineData("旅券番号: T1234567")]         // one letter
    [InlineData("旅券番号: TKK1234567")]       // three letters
    [InlineData("旅券番号: 1234567")]
    public void Passport_is_not_detected_without_label_or_exact_shape(string text) =>
        Assert.Empty(Run(new JpPassportCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- driver's licence

    [Theory]
    [InlineData("運転免許証番号：123456789012", "123456789012")]
    [InlineData("免許証番号 1234-5678-9012", "1234-5678-9012")]
    [InlineData("運転免許証の番号は123456789012です", "123456789012")]
    public void DriverLicense_labelled_twelve_digits_is_detected(string text, string expectedSlice)
    {
        var found = Assert.Single(Run(new JpDriverLicenseCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.JpDriverLicense, found.PiiType);
        Assert.Equal(RiskLevel.Level3, found.RiskLevel);
        Assert.Equal("jp.driver_license", found.DetectorId.Value);
        Assert.Equal("123456789012", found.Canonical!.Value.Value);
    }

    [Theory]
    [InlineData("123456789012")]
    [InlineData("運転免許証番号：12345678901")]
    [InlineData("運転免許証番号：1234567890123")]
    [InlineData("追跡番号：123456789012")]
    public void DriverLicense_is_not_detected_without_label_or_twelve_digits(string text) =>
        Assert.Empty(Run(new JpDriverLicenseCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- residence card

    [Theory]
    [InlineData("在留カード番号 AB12345678CD", "AB12345678CD")]
    [InlineData("在留カード番号：ab12345678cd", "ab12345678cd")]
    public void ResidenceCard_labelled_letters_digits_letters_is_detected(string text, string expectedSlice)
    {
        var found = Assert.Single(Run(new JpResidenceCardCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.JpResidenceCard, found.PiiType);
        Assert.Equal(RiskLevel.Level3, found.RiskLevel);
        Assert.Equal("jp.residence_card", found.DetectorId.Value);
        Assert.Equal("AB12345678CD", found.Canonical!.Value.Value);
    }

    [Theory]
    [InlineData("AB12345678CD")]
    [InlineData("在留カード番号 AB1234567CD")]
    [InlineData("在留カード番号 AB12345678C")]
    [InlineData("在留カード番号 A112345678CD")]
    public void ResidenceCard_is_not_detected_without_label_or_exact_shape(string text) =>
        Assert.Empty(Run(new JpResidenceCardCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- bank account

    [Theory]
    [InlineData("口座番号：1234567", "1234567")]
    [InlineData("口座番号 7654321", "7654321")]
    [InlineData("普通 1234567", "1234567")]
    [InlineData("普通預金　1234567", "1234567")]
    [InlineData("当座：1234567", "1234567")]
    public void BankAccount_labelled_seven_digits_is_detected(string text, string expectedSlice)
    {
        var found = Assert.Single(Run(new JpBankAccountCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.BankAccount, found.PiiType);
        Assert.Equal(RiskLevel.Level3, found.RiskLevel);
        Assert.Equal("jp.bank_account", found.DetectorId.Value);
    }

    [Theory]
    [InlineData("1234567")]
    [InlineData("口座番号：123456")]
    [InlineData("口座番号：12345678")]
    [InlineData("普通 12345678")]
    [InlineData("電話 1234567")]
    public void BankAccount_is_not_detected_without_label_or_exact_length(string text) =>
        Assert.Empty(Run(new JpBankAccountCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- phone

    [Theory]
    [InlineData("連絡先 090-1234-5678です", "090-1234-5678", "09012345678")]
    [InlineData("09012345678", "09012345678", "09012345678")]
    [InlineData("080 1234 5678", "080 1234 5678", "08012345678")]
    [InlineData("070-1234-5678", "070-1234-5678", "07012345678")]
    [InlineData("050-1234-5678", "050-1234-5678", "05012345678")]
    [InlineData("０９０－１２３４－５６７８", "０９０－１２３４－５６７８", "09012345678")]
    [InlineData("+81 90-1234-5678", "+81 90-1234-5678", "09012345678")]
    [InlineData("+81-90-1234-5678", "+81-90-1234-5678", "09012345678")]
    [InlineData("+81 3-1234-5678", "+81 3-1234-5678", "0312345678")]
    [InlineData("03-1234-5678", "03-1234-5678", "0312345678")]
    [InlineData("06-1234-5678", "06-1234-5678", "0612345678")]
    [InlineData("(03)1234-5678", "(03)1234-5678", "0312345678")]
    [InlineData("075-123-4567", "075-123-4567", "0751234567")]
    [InlineData("0467-12-3456", "0467-12-3456", "0467123456")]
    public void Phone_is_detected_at_level2(string text, string expectedSlice, string canonical)
    {
        var found = Assert.Single(Run(new JpPhoneCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.Phone, found.PiiType);
        Assert.Equal(RiskLevel.Level2, found.RiskLevel);
        Assert.Equal("jp.phone", found.DetectorId.Value);
        Assert.Equal(canonical, found.Canonical!.Value.Value);
        Assert.Equal(315, found.ResolutionRank);
    }

    [Theory]
    [InlineData("090-1234-567")]          // too short
    [InlineData("1090-1234-5678")]        // digit run continues on the left
    [InlineData("090-1234-56789")]        // digit run continues on the right
    [InlineData("0120-123-456")]          // toll-free service number, not a person
    [InlineData("0570-123-456")]
    [InlineData("0800-123-4567")]
    [InlineData("000-1234-5678")]
    [InlineData("2024-01-15")]            // a date
    [InlineData("02-1234-5678")]          // not an assigned Japanese area shape (the two-digit area codes are 03, 04 and 06)
    [InlineData("0312345678")]            // a bare 10-digit run: not enough on its own
    [InlineData("100-0001")]              // a postal code
    [InlineData("090-123-4567")]          // a mobile prefix in a landline grouping
    public void Phone_is_not_detected_for_near_misses(string text) =>
        Assert.Empty(Run(new JpPhoneCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- address

    [Theory]
    [InlineData("〒100-0001 東京都千代田区千代田1-1", "〒100-0001 東京都千代田区千代田1-1")]
    [InlineData("住所：東京都千代田区千代田1丁目1番1号", "東京都千代田区千代田1丁目1番1号")]
    [InlineData("東京都千代田区千代田一丁目一番一号", "東京都千代田区千代田一丁目一番一号")]
    [InlineData("大阪府大阪市北区梅田3丁目1番3号", "大阪府大阪市北区梅田3丁目1番3号")]
    [InlineData("北海道札幌市中央区北1条西2丁目", "北海道札幌市中央区北1条西2丁目")]
    [InlineData("東京都千代田区千代田1-1に送ってください", "東京都千代田区千代田1-1")]
    [InlineData("東京都渋谷区神南１－２－３", "東京都渋谷区神南１－２－３")]
    [InlineData("東京都渋谷区神南1-2-3 サンプルビル302号室", "東京都渋谷区神南1-2-3 サンプルビル302号室")]
    [InlineData("〒1000001東京都千代田区千代田1-1", "〒1000001東京都千代田区千代田1-1")]
    public void Address_prefecture_municipality_and_block_is_detected_at_level2(string text, string expectedSlice)
    {
        var found = Assert.Single(Run(new JpAddressCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.Address, found.PiiType);
        Assert.Equal(RiskLevel.Level2, found.RiskLevel);
        Assert.Equal("jp.address", found.DetectorId.Value);
        Assert.Equal(335, found.ResolutionRank);
    }

    [Theory]
    [InlineData("東京都千代田区")]                    // area only: no dwelling
    [InlineData("東京都")]
    [InlineData("千代田区千代田1-1")]                // no prefecture
    [InlineData("〒100-0001")]                       // a postal code alone
    [InlineData("東京都は人口が多いです")]
    [InlineData("京都の旅行は楽しかった")]
    [InlineData("東京都千代田区について話します")]
    public void Address_is_not_detected_without_prefecture_municipality_and_block(string text) =>
        Assert.Empty(Run(new JpAddressCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- name

    [Theory]
    [InlineData("氏名：山田 太郎", "山田 太郎", RiskLevel.Level2, DetectionConfidence.High)]
    [InlineData("氏名: 山田太郎", "山田太郎", RiskLevel.Level2, DetectionConfidence.High)]
    [InlineData("お名前　佐藤　花子", "佐藤　花子", RiskLevel.Level1, DetectionConfidence.Medium)]   // a bare blank is no explicit boundary: asks, never rewrites silently
    [InlineData("氏名は田中一郎です", "田中一郎", RiskLevel.Level1, DetectionConfidence.Medium)]   // the subject-particle form only ever asks
    [InlineData("フリガナ：ヤマダ タロウ", "ヤマダ タロウ", RiskLevel.Level2, DetectionConfidence.High)]
    [InlineData("氏名：Taro Yamada", "Taro Yamada", RiskLevel.Level2, DetectionConfidence.High)]
    [InlineData("名前: 佐藤花子", "佐藤花子", RiskLevel.Level1, DetectionConfidence.Medium)]
    [InlineData("Name: 山田太郎", "山田太郎", RiskLevel.Level1, DetectionConfidence.Medium)]
    public void Name_labelled_value_is_detected(string text, string expectedSlice, RiskLevel level, DetectionConfidence confidence)
    {
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        Assert.Equal(expectedSlice, Slice(text, found));
        Assert.Equal(PiiType.Name, found.PiiType);
        Assert.Equal(level, found.RiskLevel);
        Assert.Equal(confidence, found.Confidence);
        Assert.Equal("jp.name", found.DetectorId.Value);
        Assert.Equal(355, found.ResolutionRank);
    }

    [Theory]
    [InlineData("山田太郎")]                 // no label: a name without context is not detected
    [InlineData("山田様")]                   // honorific alone: deferred, too ambiguous
    [InlineData("氏名：")]                    // label without value
    [InlineData("名前: iPhone")]            // generic label, Latin value
    [InlineData("名前: 12345")]
    [InlineData("氏名：です")]                // only a copula, no name
    [InlineData("Name: John Smith")]        // English label with a Latin value belongs to the U.S. pack, not this one
    public void Name_is_not_detected_without_label_or_a_name_shaped_value(string text) =>
        Assert.Empty(Run(new JpNameCandidateDetector(), text));

    // ---------------------------------------------------------------------------------------------------------------- the pack as a whole

    [Fact]
    public void Pack_has_exactly_the_eight_approved_identities_with_frozen_ranks()
    {
        var detectors = JpIntegrationCandidates.CreateDetectors();
        var byId = detectors.ToDictionary(d => d.Id.Value, d => d.ResolutionRank, StringComparer.Ordinal);
        Assert.Equal(8, detectors.Count);
        Assert.Equal(35, byId["jp.my_number"]);
        Assert.Equal(36, byId["jp.driver_license"]);
        Assert.Equal(160, byId["jp.passport"]);
        Assert.Equal(180, byId["jp.residence_card"]);
        Assert.Equal(190, byId["jp.bank_account"]);
        Assert.Equal(315, byId["jp.phone"]);
        Assert.Equal(335, byId["jp.address"]);
        Assert.Equal(355, byId["jp.name"]);
        Assert.All(detectors, d => Assert.Equal(DetectorReadinessState.Ready, d.Readiness));
        Assert.Equal(
            JpIntegrationCandidates.DetectorIds.Select(i => i.Value).OrderBy(x => x, StringComparer.Ordinal),
            byId.Keys.OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void Every_pack_detector_registers_in_the_real_registry()
    {
        var registry = DetectorRegistry.Create(JpIntegrationCandidates.CreateDetectors());
        Assert.Equal(8, registry.All.Count);
    }

    [Fact]
    public void A_long_text_full_of_prefecture_names_is_scanned_in_linear_time()
    {
        // Regression: the address core once searched for house-number elements to the END of the text for every prefecture hit (quadratic: ~10 s for 2.4 MB).
        string text = string.Concat(Enumerable.Repeat("東京都市区町村", 100_000));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Empty(Run(new JpAddressCandidateDetector(), text));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
    }

    [Fact]
    public void Detection_never_throws_on_hostile_text_and_never_returns_a_span_outside_the_text()
    {
        string[] hostile =
        [
            "", "\0", new string('東', 5000), new string('9', 5000), "マイナンバー" + new string(' ', 4000),
            "東京都" + new string('区', 3000), "\ud83d", "〒" + new string('1', 3000), "氏名：" + new string('山', 4000),
            "口座番号" + new string('0', 100), "+81 " + new string('9', 400), "(((((((((((" + new string('0', 100),
        ];
        foreach (var text in hostile)
        {
            foreach (var detector in JpIntegrationCandidates.CreateDetectors())
            {
                foreach (var c in detector.Detect(new DetectionContext(NormalizedView.Build(text))))
                {
                    Assert.InRange(c.Span.Start, 0, text.Length);
                    Assert.True(c.Span.Length > 0 && c.Span.End <= text.Length);
                }
            }
        }
    }
}
