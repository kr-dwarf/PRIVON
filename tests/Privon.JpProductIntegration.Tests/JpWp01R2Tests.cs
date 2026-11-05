using System.Text;
using Privon.Core;
using Privon.Detection;
using Privon.JpProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-WP01R2). Detector-level companions of the end-to-end tests in Privon.App.Tests/JapanWp01R2EndToEndTests.cs (findings N-1..N-6). Synthetic data only.
public sealed class JpWp01R2Tests
{
    private static IReadOnlyList<DetectionCandidate> Run(IDetector detector, string text) =>
        detector.Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    private const string Address = "東京都新宿区西新宿2-8-1";

    // ------------------------------------------------------------------------------------------------------------------ N-1

    [Theory]
    [InlineData("03-1234-5678")]
    [InlineData("電話 03-1234-5678")]
    [InlineData("010-1234-5678")]
    [InlineData("090-1234-5678")]
    [InlineData("+81 3-1234-5678")]
    [InlineData("901231-1234567")]
    [InlineData("4111 1111 1111 1111")]
    [InlineData("123456789012")]
    public void N1_the_address_ends_at_its_own_house_number_whatever_digits_follow(string tail)
    {
        string text = $"{Address} {tail}";
        var found = Assert.Single(Run(new JpAddressCandidateDetector(), text));
        Assert.Equal(Address, Slice(text, found));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室")]
    [InlineData("東京都新宿区西新宿2丁目8番1号")]
    [InlineData("東京都新宿区西新宿2-8-1 ABCタワー 3F")]
    public void N1_a_legitimate_room_or_building_after_the_house_number_is_still_part_of_the_address(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(new JpAddressCandidateDetector(), text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1")]
    [InlineData("東京都新宿区西新宿2-8-1234567")]    // a digit run longer than a house number element is not one
    public void N1_a_hyphen_chain_must_not_start_or_end_inside_a_longer_digit_run(string text)
    {
        foreach (var c in Run(new JpAddressCandidateDetector(), text))
        {
            Assert.False(c.Span.End < text.Length && char.IsAsciiDigit(text[c.Span.End]) && char.IsAsciiDigit(text[c.Span.End - 1]), "span ends inside a digit run");
        }
    }

    // ------------------------------------------------------------------------------------------------------------------ N-2

    [Theory]
    [InlineData("氏名: 山田 太郎 住所 東京都新宿区", "山田 太郎", RiskLevel.Level2)]
    [InlineData("氏名 山田太郎 生年月日 1990/1/1", "山田太郎", RiskLevel.Level2)]
    [InlineData("お名前 佐藤花子 電話 090-1234-5678", "佐藤花子", RiskLevel.Level2)]
    [InlineData("氏名: 山田 太郎 電話番号 090-1234-5678", "山田 太郎", RiskLevel.Level2)]
    [InlineData("氏名：山田太郎 年齢 30 性別 男", "山田太郎", RiskLevel.Level2)]
    [InlineData("お名前　佐藤　花子", "佐藤　花子", RiskLevel.Level1)]
    public void N2_the_name_ends_before_the_next_field_and_is_structured_only_with_field_evidence(string text, string expected, RiskLevel level)
    {
        var found = Assert.Single(Run(new JpNameCandidateDetector(), text));
        Assert.Equal(expected, Slice(text, found));
        Assert.Equal(level, found.RiskLevel);
    }

    // ------------------------------------------------------------------------------------------------------------------ N-3 / N-4

    [Theory]
    [InlineData("氏名\t電話番号")]
    [InlineData("氏名\t年齢")]
    [InlineData("氏名\t性別")]
    [InlineData("氏名\t生年月日")]
    [InlineData("氏名,メールアドレス")]
    [InlineData("氏名 | 部署")]
    [InlineData("氏名\t住所")]
    [InlineData("名前\t電話番号\t住所")]
    public void N3_a_field_header_is_not_a_name(string text) => Assert.Empty(Run(new JpNameCandidateDetector(), text));

    [Theory]
    [InlineData("氏名：等々力 太郎", "等々力 太郎")]
    [InlineData("ふりがな：からさわ たろう", "からさわ たろう")]
    [InlineData("氏名：等々力太郎", "等々力太郎")]
    public void N4_a_real_name_that_begins_with_a_function_word_is_found_after_a_structured_label(string text, string expected) =>
        Assert.Equal(expected, Slice(text, Assert.Single(Run(new JpNameCandidateDetector(), text))));

    [Theory]
    [InlineData("氏名：から")]
    [InlineData("氏名：など")]
    [InlineData("氏名：等")]
    [InlineData("氏名 等 住所")]
    [InlineData("氏名または名称")]
    [InlineData("氏名：または名称")]
    public void N4_a_bare_function_word_or_connective_is_still_not_a_name(string text) => Assert.Empty(Run(new JpNameCandidateDetector(), text));

    // ------------------------------------------------------------------------------------------------------------------ N-5

    [Theory]
    [InlineData("普通,1234567,0312345678", "1234567")]
    [InlineData("普通,1234567,001", "1234567")]
    [InlineData("口座番号,1234567,支店", "1234567")]
    [InlineData("当座\t1234567\t001", "1234567")]
    public void N5_a_delimited_account_cell_is_not_a_thousands_group(string text, string expected) =>
        Assert.Equal(expected, Slice(text, Assert.Single(Run(new JpBankAccountCandidateDetector(), text))));

    // ------------------------------------------------------------------------------------------------------------------ N-6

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
        "\uD83D😀\uDE00",
        "氏名：𠮷田 \uD842",
    ];

    public static IEnumerable<object[]> NastyIndexes() => Enumerable.Range(0, NastyInputs.Length).Select(i => new object[] { i });

    [Theory]
    [MemberData(nameof(NastyIndexes))]
    public void N6_no_detector_ever_throws_or_emits_a_canonical_value_that_is_not_a_valid_scalar_sequence(int index)
    {
        string text = NastyInputs[index];
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        foreach (var detector in JpIntegrationCandidates.CreateDetectors())
        {
            foreach (var c in Run(detector, text))
            {
                _ = strict.GetBytes(c.Canonical!.Value.Value);
                Assert.True(c.Span.Length > 0 && c.Span.End <= text.Length);
                Assert.False(char.IsLowSurrogate(text[c.Span.Start]) && c.Span.Start > 0 && char.IsHighSurrogate(text[c.Span.Start - 1]), "span starts inside a surrogate pair");
                Assert.False(char.IsHighSurrogate(text[c.Span.End - 1]) && c.Span.End < text.Length && char.IsLowSurrogate(text[c.Span.End]), "span ends inside a surrogate pair");
            }
        }
    }
}
