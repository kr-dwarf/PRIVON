using System.Text;
using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-WP01R2). Findings N-1..N-6 of the final remediation security review, observed through the REAL chain: Japan pipeline (registry, family stage, contract
// resolver) -> ContextRiskAdjuster -> trust -> base policy -> category policy -> alias assignment -> replacement. SYNTHETIC data only.
public sealed class JapanWp01R2EndToEndTests
{
    private static readonly ForegroundTargetSnapshot Target = new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");

    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Read() => CountrySettingObservation.Missing;
    }

    private sealed class Activation(CountryChoiceState state) : IUsActivationSource, IJpActivationSource
    {
        public CountryChoiceState Read() => state;
    }

    private static DetectionPipeline PipelineFor(bool japanOn)
    {
        var usChoice = new Choice();
        var us = UsGatedOptInOwner.Create(usChoice, new Activation(CountryChoiceState.Missing), UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, new Choice(), new Activation(japanOn ? CountryChoiceState.On : CountryChoiceState.Missing));
        return jp.CurrentPipeline();
    }

    private sealed record Final(string Text, IReadOnlyList<AliasAssignment> Assignments)
    {
        public IEnumerable<AliasAssignment> Of(string detectorId) =>
            Assignments.Where(a => a.Decision.Candidate.Candidate.DetectorId.Value == detectorId);

        public AliasAssignment Single(string detectorId) => Assert.Single(Of(detectorId));

        public string Slice(string input, AliasAssignment a) =>
            input.Substring(a.Decision.Candidate.Candidate.Span.Start, a.Decision.Candidate.Candidate.Span.Length);
    }

    private static Final Run(string input, bool japanOn = true, ProtectionCategorySettings? settings = null)
    {
        var processor = new ClipboardPrivacyProcessor(
            PipelineFor(japanOn), new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(settings ?? ProtectionCategorySettings.AllOn));
        var (_, assignments) = processor.ProcessWithAssignments(Target, new ClipboardTextSnapshot(1, true, input));
        assignments ??= [];
        return new Final(AliasReplacer.Apply(input, assignments), assignments);
    }

    private static readonly ProtectionCategorySettings AllOn = ProtectionCategorySettings.AllOn;
    private static readonly ProtectionCategorySettings AddressOff = ProtectionCategorySettings.AllOn with { AddressEnabled = false };
    private static readonly ProtectionCategorySettings PhoneOff = ProtectionCategorySettings.AllOn with { PhoneEnabled = false };

    private const string Address = "東京都新宿区西新宿2-8-1";

    // ============================================================================================================================ N-1

    [Theory]
    [InlineData("03-1234-5678", "jp.phone")]
    [InlineData("電話 03-1234-5678", "jp.phone")]
    [InlineData("010-1234-5678", "kr.phone")]
    [InlineData("090-1234-5678", "jp.phone")]
    public void N1_matrix_1_japan_on_address_on_phone_on_the_address_never_absorbs_the_phone(string tail, string phoneDetector)
    {
        string input = $"{Address} {tail}";
        var result = Run(input, japanOn: true, AllOn);

        var address = result.Single("jp.address");
        Assert.Equal(Address, result.Slice(input, address));
        Assert.Equal(CandidateDisposition.Protect, address.Decision.Disposition);
        var phone = result.Single(phoneDetector);
        Assert.Equal(CandidateDisposition.Protect, phone.Decision.Disposition);
        Assert.DoesNotContain("1234-5678", result.Text);
        Assert.Contains("[주소1]", result.Text);
        Assert.Contains("[전화번호1]", result.Text);
    }

    [Theory]
    [InlineData("03-1234-5678", "jp.phone")]
    [InlineData("電話 03-1234-5678", "jp.phone")]
    [InlineData("010-1234-5678", "kr.phone")]
    public void N1_matrix_2_japan_on_address_off_phone_on_the_phone_is_still_protected(string tail, string phoneDetector)
    {
        string input = $"{Address} {tail}";
        var result = Run(input, japanOn: true, AddressOff);

        Assert.Equal(CandidateDisposition.Bypass, result.Single("jp.address").Decision.Disposition);   // the user's choice: the address stays as typed ...
        Assert.Equal(CandidateDisposition.Protect, result.Single(phoneDetector).Decision.Disposition);  // ... but the phone must not stay with it
        Assert.Contains(Address, result.Text);
        Assert.DoesNotContain("1234-5678", result.Text);
        Assert.Contains("[전화번호1]", result.Text);
    }

    [Theory]
    [InlineData("03-1234-5678", "jp.phone")]
    [InlineData("電話 03-1234-5678", "jp.phone")]
    [InlineData("010-1234-5678", "kr.phone")]
    public void N1_matrix_3_japan_on_address_on_phone_off_the_address_is_protected_and_the_phone_stays(string tail, string phoneDetector)
    {
        string input = $"{Address} {tail}";
        var result = Run(input, japanOn: true, PhoneOff);

        Assert.Equal(CandidateDisposition.Protect, result.Single("jp.address").Decision.Disposition);
        Assert.Equal(CandidateDisposition.Bypass, result.Single(phoneDetector).Decision.Disposition);
        Assert.Contains("1234-5678", result.Text);
        Assert.DoesNotContain("西新宿", result.Text);
        Assert.Contains("[주소1]", result.Text);
    }

    [Fact]
    public void N1_matrix_4_japan_off_phone_on_a_korean_phone_next_to_an_address_is_protected_and_the_address_is_untouched()
    {
        string input = $"{Address} 010-1234-5678";
        var result = Run(input, japanOn: false, AllOn);

        Assert.Empty(result.Of("jp.address"));
        Assert.Equal(CandidateDisposition.Protect, result.Single("kr.phone").Decision.Disposition);
        Assert.Equal($"{Address} [전화번호1]", result.Text);
    }

    [Theory]
    [InlineData("901231-1234567", "kr.rrn")]
    [InlineData("4111 1111 1111 1111", "global.card")]
    public void N1_matrix_5_a_level3_value_next_to_an_address_keeps_its_own_span_and_the_address_keeps_its_own(string tail, string level3Detector)
    {
        string input = $"{Address} {tail}";
        foreach (var settings in new[] { AllOn, AddressOff })
        {
            var result = Run(input, japanOn: true, settings);

            var level3 = result.Single(level3Detector);
            Assert.Equal(tail, result.Slice(input, level3));
            Assert.Equal(CandidateDisposition.NeedsDecision, level3.Decision.Disposition);
            var address = result.Single("jp.address");
            Assert.Equal(Address, result.Slice(input, address));
            Assert.Equal(settings.AddressEnabled ? CandidateDisposition.Protect : CandidateDisposition.Bypass, address.Decision.Disposition);
        }
    }

    [Theory]
    [InlineData("901231-1234567")]
    [InlineData("4111 1111 1111 1111")]
    [InlineData("010-1234-5678")]
    public void N1_the_level3_and_korean_candidates_are_identical_with_japan_on_and_off_apart_from_the_address(string tail)
    {
        string input = $"{Address} {tail}";
        string Key(AliasAssignment a) => $"{a.Decision.Candidate.Candidate.DetectorId.Value}|{a.Decision.Candidate.Candidate.Span}|{a.Decision.Disposition}";
        var off = Run(input, japanOn: false).Assignments.Select(Key).OrderBy(x => x).ToList();
        var on = Run(input, japanOn: true).Assignments.Where(a => a.Decision.Candidate.Candidate.DetectorId.Value != "jp.address").Select(Key).OrderBy(x => x).ToList();
        Assert.Equal(off, on);
    }

    // ============================================================================================================================ N-2

    [Fact]
    public void N2_a_name_before_an_address_label_on_one_line_is_protected_without_the_address_label()
    {
        string input = "氏名: 山田 太郎 住所 東京都新宿区";
        var result = Run(input);
        var name = result.Single("jp.name");
        Assert.Equal("山田 太郎", result.Slice(input, name));
        Assert.Equal(CandidateDisposition.Protect, name.Decision.Disposition);
        Assert.Equal("氏名: [이름1] 住所 東京都新宿区", result.Text);
    }

    [Fact]
    public void N2_a_space_separated_name_followed_by_a_known_field_label_is_protected_as_a_structured_record()
    {
        string input = "氏名 山田太郎 生年月日 1990/1/1";
        var result = Run(input);
        var name = result.Single("jp.name");
        Assert.Equal("山田太郎", result.Slice(input, name));
        Assert.Equal(CandidateDisposition.Protect, name.Decision.Disposition);
        Assert.Equal("氏名 [이름1] 生年月日 1990/1/1", result.Text);
    }

    [Fact]
    public void N2_a_name_followed_by_a_phone_field_is_protected_and_the_phone_is_its_own_candidate()
    {
        string input = "お名前 佐藤花子 電話 090-1234-5678";
        var result = Run(input);
        var name = result.Single("jp.name");
        Assert.Equal("佐藤花子", result.Slice(input, name));
        Assert.Equal(CandidateDisposition.Protect, name.Decision.Disposition);
        Assert.Equal(CandidateDisposition.Protect, result.Single("jp.phone").Decision.Disposition);
        Assert.Equal("お名前 [이름1] 電話 [전화번호1]", result.Text);
    }

    [Theory]
    [InlineData("氏名：山田太郎さんの情報を登録しました")]
    [InlineData("氏名 または 名称 住所")]
    [InlineData("氏名を入力してください 住所")]
    public void N2_prose_is_still_not_over_protected(string input)
    {
        var result = Run(input);
        Assert.Empty(result.Of("jp.name"));
        Assert.Equal(input, result.Text);
    }

    [Fact]
    public void N2_a_space_separated_name_with_no_field_evidence_still_only_asks()
    {
        string input = "お名前　佐藤　花子";
        var name = Run(input).Single("jp.name");
        Assert.Equal(CandidateDisposition.NeedsDecision, name.Decision.Disposition);     // Level 1 Medium: never rewritten silently
    }

    [Fact]
    public void N2_documented_level1_downgrade_near_a_sample_marker_bypasses_by_the_shared_policy()
    {
        // CHARACTERIZATION of the shared policy (not changed here): a Level 1 candidate near a sample marker steps down to Low and is then bypassed. This is why the
        // structured, field-evidenced forms above are Level 2: they must not depend on it.
        string input = "氏名は田中一郎です (sample)";
        var name = Run(input).Single("jp.name");
        Assert.Equal(CandidateDisposition.Bypass, name.Decision.Disposition);

        string structured = "氏名: 山田 太郎 住所 東京都新宿区 (sample)";
        Assert.Equal(CandidateDisposition.Protect, Run(structured).Single("jp.name").Decision.Disposition);
    }

    // ============================================================================================================================ N-3 / N-4

    [Theory]
    [InlineData("氏名\t電話番号")]
    [InlineData("氏名\t年齢\t性別")]
    [InlineData("氏名,生年月日,住所")]
    [InlineData("| 氏名 | メールアドレス | 部署 |")]
    [InlineData("氏名\t住所")]
    [InlineData("名前\t電話番号\t住所")]
    [InlineData("お名前,メールアドレス")]
    public void N3_table_headers_are_never_replaced_as_names(string header)
    {
        var result = Run(header);
        Assert.Empty(result.Of("jp.name"));
        Assert.Equal(header, result.Text);
    }

    [Theory]
    [InlineData("氏名：等々力 太郎", "等々力 太郎")]
    [InlineData("ふりがな：からさわ たろう", "からさわ たろう")]
    [InlineData("氏名\t等々力太郎\t年齢", "等々力太郎")]
    public void N4_a_real_name_that_starts_like_a_function_word_is_protected_after_a_structured_label(string input, string expected)
    {
        var result = Run(input);
        var name = result.Single("jp.name");
        Assert.Equal(expected, result.Slice(input, name));
        Assert.Equal(CandidateDisposition.Protect, name.Decision.Disposition);
    }

    // ============================================================================================================================ N-5

    [Fact]
    public void N5_a_csv_row_with_an_account_number_and_a_phone_number_gets_the_exact_account_span()
    {
        string input = "普通,1234567,0312345678";
        var result = Run(input);
        var bank = result.Single("jp.bank_account");
        Assert.Equal("1234567", result.Slice(input, bank));
        Assert.Equal(CandidateDisposition.NeedsDecision, bank.Decision.Disposition);
        Assert.Equal("0312345678", input.Substring(input.Length - 10));      // the bare ten-digit phone run is deliberately not claimed (deferred, see docs)
    }

    [Theory]
    [InlineData("普通,1234567,001")]
    [InlineData("普通\t1234567\t001")]
    [InlineData("| 普通 | 1234567 | 001 |")]
    public void N5_csv_tsv_and_markdown_cells_are_not_thousands_groups(string input)
    {
        Assert.Equal("1234567", Run(input).Single("jp.bank_account") is { } a ? input.Substring(a.Decision.Candidate.Candidate.Span.Start, a.Decision.Candidate.Candidate.Span.Length) : null);
    }

    [Theory]
    [InlineData("普通預金 1234567円")]
    [InlineData("当座：5000000円")]
    [InlineData("普通 1,234,567円")]
    [InlineData("普通 1234567,000")]
    [InlineData("普通,1234567円")]
    [InlineData("普通 1234567.5")]
    public void N5_amounts_are_still_not_account_numbers(string input) =>
        Assert.Empty(Run(input).Of("jp.bank_account"));

    // ============================================================================================================================ N-6

    // Passed by index: xunit would serialize a lone surrogate in theory data as U+FFFD and the test would silently stop testing it.
    private static readonly string[] NastyInputs =
    [
        "東京都港区1-1 \uD83Dビル",
        "東京都港区1-1\uD83D",
        "東京都新宿区西新宿2-8-1 \uDE00ビル 101号室",
        "氏名：山田\uD83D太郎",
        "氏名：\uDE00山田",
        "氏名：山田 \uD83D",
        "口座番号：\uD83D1234567",
        "旅券番号：TK1234567\uD83D",
        "マイナンバー：\uD83D123456789018",
        "氏名：﫚田 太郎",
        "東京都港区1-1 﫚ビル",
        "﩮",
        "氏名：山田￾太郎",
        "東京都港区1-1 ﷐ビル",
    ];

    public static IEnumerable<object[]> NastyIndexes() => Enumerable.Range(0, NastyInputs.Length).Select(i => new object[] { i });

    [Theory]
    [MemberData(nameof(NastyIndexes))]
    public void N6_malformed_unicode_never_fails_the_scan_and_never_produces_an_invalid_canonical_value(int index)
    {
        string japanese = NastyInputs[index];
        string input = "連絡先 010-1234-5678 カード 4111 1111 1111 1111 備考 " + japanese;     // the Japanese payload last, so no digit run of it touches the card number
        var detection = PipelineFor(japanOn: true).Detect(input);                       // must not throw

        Assert.Contains(detection.Candidates, c => c.DetectorId.Value == "kr.phone");          // Korean and Global protection survived
        Assert.Contains(detection.Candidates, c => c.DetectorId.Value == "global.card");
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        foreach (var c in detection.Candidates)
        {
            _ = strict.GetBytes(c.Canonical!.Value.Value);                              // a valid Unicode scalar sequence
            Assert.False(char.IsLowSurrogate(input[c.Span.Start]) && c.Span.Start > 0 && char.IsHighSurrogate(input[c.Span.Start - 1]), "span starts inside a surrogate pair");
            Assert.False(char.IsHighSurrogate(input[c.Span.End - 1]) && c.Span.End < input.Length && char.IsLowSurrogate(input[c.Span.End]), "span ends inside a surrogate pair");
        }
    }

    [Theory]
    [MemberData(nameof(NastyIndexes))]
    public void N6_the_full_chain_still_protects_the_korean_phone_and_never_reports_a_failed_scan_as_a_clean_one(int index)
    {
        string japanese = NastyInputs[index];
        string input = "連絡先 010-1234-5678 " + japanese;
        var result = Run(input);                                                         // must not throw: an invalid scan is never reported as a clean one

        var phone = result.Single("kr.phone");                                           // Korean protection survived the malformed Japanese text
        Assert.Equal(CandidateDisposition.Protect, phone.Decision.Disposition);
        Assert.Contains("[전화번호1]", result.Text);
        Assert.DoesNotContain("010-1234-5678", result.Text);    }
}
