using Privon.Detection;
using Privon.JpProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-WP01R2.1). Detector-level tests for R2-1 (what follows "丁目") and R2-2 (an extension that skips other fields). The end-to-end companions are in
// Privon.App.Tests/JapanWp01R21EndToEndTests.cs. Synthetic data only.
public sealed class JpWp01R21Tests
{
    private static IReadOnlyList<DetectionCandidate> Run(string text) =>
        new JpAddressCandidateDetector().Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    private const string ChomeAddress = "東京都新宿区西新宿2丁目";

    // ------------------------------------------------------------------------------------------------------------------ R2-1

    [Theory]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("4111 1111 1111 1111")]
    [InlineData("110-123-456789")]
    [InlineData("123-45-6789")]
    [InlineData("202-555-0123")]
    [InlineData("901231-1234567")]
    [InlineData("010-1234-5678")]
    [InlineData("03-1234-5678")]
    [InlineData("1234567")]
    public void R21_the_address_ends_at_chome_when_an_independent_number_follows(string tail)
    {
        string text = $"{ChomeAddress} {tail}";
        var found = Assert.Single(Run(text));
        Assert.Equal(ChomeAddress, Slice(text, found));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2丁目8")]
    [InlineData("東京都新宿区西新宿2丁目8-1")]
    [InlineData("東京都新宿区西新宿2丁目8-1-5")]
    [InlineData("東京都新宿区西新宿2丁目8番1号")]
    [InlineData("東京都新宿区西新宿2丁目 8番 1号")]
    [InlineData("東京都新宿区西新宿2丁目 8")]
    [InlineData("東京都新宿区西新宿2丁目123-45")]
    [InlineData("東京都千代田区千代田1丁目1番1号")]
    [InlineData("東京都新宿区西新宿3丁目 4番 5号")]
    [InlineData("東京都新宿区西新宿2丁目8番1号 パークビル 101号室")]
    public void R21_a_real_chome_address_keeps_its_whole_house_number(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2丁目 12345678")]
    [InlineData("東京都新宿区西新宿2-8-1 12345")]
    [InlineData("東京都新宿区西新宿2丁目 8123456")]
    public void R21_a_span_never_ends_inside_a_digit_run(string text)
    {
        foreach (var c in Run(text))
        {
            Assert.False(c.Span.End < text.Length && char.IsAsciiDigit(text[c.Span.End]) && char.IsAsciiDigit(text[c.Span.End - 1]), "span ends inside a digit run");
        }
    }

    // ------------------------------------------------------------------------------------------------------------------ R2-2

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678")]
    [InlineData("東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678 住所 東京都港区1-1")]
    [InlineData("東京都新宿区西新宿2-8-1 お名前 佐藤花子 電話 9876-5432")]
    [InlineData("東京都新宿区西新宿2-8-1 備考 これは文章です 2-3")]
    public void R22_the_extension_never_crosses_another_field_or_a_sentence(string text)
    {
        var first = Run(text).OrderBy(c => c.Span.Start).First();
        Assert.Equal("東京都新宿区西新宿2-8-1", Slice(text, first));
    }

    [Theory]
    [InlineData("東京都新宿区 氏名 山田太郎 電話 1234-5678")]
    [InlineData("東京都新宿区 氏名 山田太郎 2-3")]
    public void R22_fields_between_the_municipality_and_a_number_are_not_a_town_name(string text) => Assert.Empty(Run(text));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1  101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室")]
    [InlineData("東京都渋谷区神南1-2-3パークビル101号室")]
    [InlineData("東京都 新宿区 西新宿2-8-1")]
    [InlineData("東京都　新宿区　西新宿2丁目8")]
    [InlineData("東京都新宿区西新宿2-8-1 ABCタワー 3F")]
    [InlineData("東京都新宿区西新宿2丁目8番1号 10号室")]
    public void R22_a_legitimate_blank_separated_address_or_room_is_still_one_address(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }

    // ------------------------------------------------------------------------------------------------------------------ same invariant, the other side

    [Theory]
    [InlineData("Phone: 202-555-0123 東京都新宿区西新宿2丁目", "東京都新宿区西新宿2丁目")]
    [InlineData("電話 03-1234-5678 東京都新宿区西新宿2-8-1", "東京都新宿区西新宿2-8-1")]
    [InlineData("010-1234-5678 東京都新宿区西新宿2-8-1", "東京都新宿区西新宿2-8-1")]
    [InlineData("〒160-0023 東京都新宿区西新宿2-8-1", "〒160-0023 東京都新宿区西新宿2-8-1")]
    [InlineData("160-0023 東京都新宿区西新宿2-8-1", "160-0023 東京都新宿区西新宿2-8-1")]
    public void R21_the_tail_of_a_preceding_phone_number_is_not_a_postal_code(string text, string expected) =>
        Assert.Equal(expected, Slice(text, Assert.Single(Run(text))));
}
