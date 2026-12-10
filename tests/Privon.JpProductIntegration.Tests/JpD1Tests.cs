using Privon.Detection;
using Privon.JpProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-16, D1). A building name WITHOUT a recognised building keyword, and the room number after it, were left in plain text next to a protected
// address ("東京都新宿区西新宿2-8-1 新宿ハイム 101号室" -> "[주소1] 新宿ハイム 101号室"). Detector-level tests; the end-to-end companions are in
// Privon.App.Tests/JapanD1EndToEndTests.cs. SYNTHETIC data only.
public sealed class JpD1Tests
{
    private static IReadOnlyList<DetectionCandidate> Run(string text) =>
        new JpAddressCandidateDetector().Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    private const string Address = "東京都新宿区西新宿2-8-1";

    // ------------------------------------------------------------------------------------------------------------------ D1: nothing of the address stays in plain text

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]        // the reproduced D1 case
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム101号室")]         // no blank before the room
    [InlineData("東京都新宿区西新宿2-8-1新宿ハイム101号室")]          // no blank at all
    [InlineData("東京都新宿区西新宿2-8-1　新宿ハイム　101号室")]       // ideographic blanks
    [InlineData("東京都新宿区西新宿2-8-1  新宿ハイム  101号室")]       // two blanks
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 サニーテラス 3F")]
    [InlineData("東京都新宿区西新宿2丁目8番1号 サニーテラス 202号室")]
    [InlineData("東京都新宿区西新宿2-8-1 グランド新宿 12階")]
    public void D1_a_building_name_without_a_keyword_and_its_room_are_part_of_the_address(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }

    // ------------------------------------------------------------------------------------------------------------------ the extension stays as narrow as the evidence

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室に届けてください", "東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室 氏名 山田太郎 電話 03-1234-5678", "東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    [InlineData("住所 東京都新宿区西新宿2-8-1 新宿ハイム 101号室、電話 03-1234-5678", "東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    public void D1_the_span_ends_at_the_room_and_never_takes_the_text_after_it(string text, string expected) =>
        Assert.Equal(expected, Slice(text, Assert.Single(Run(text))));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム")]                                   // a name with no room: not provably a building
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 03-1234-5678")]                      // an independent number is never a room
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 12345")]
    [InlineData("東京都新宿区西新宿2-8-1 に行きます 3階")]                               // a sentence (hiragana) is never a building name
    [InlineData("東京都新宿区西新宿2-8-1 備考 101号室")]                                 // a field label is never a building name
    [InlineData("東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678")]
    [InlineData("東京都新宿区西新宿2-8-1 備考 これは文章です 2-3")]
    [InlineData("東京都新宿区西新宿2-8-1 電話 101号室")]
    public void D1_what_is_not_provably_a_building_and_room_stays_outside_the_address(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1\n新宿ハイム 101号室")]                           // a line break is a field boundary: nothing is joined across it (unchanged)
    [InlineData("東京都新宿区西新宿2-8-1\r\n新宿ハイム 101号室")]
    public void D1_an_address_is_still_never_extended_across_a_line_break(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("新宿ハイム 101号室")]
    [InlineData("新宿ハイムは駅から徒歩5分の人気物件です。")]
    [InlineData("サニーテラス 202号室に引っ越します")]
    public void D1_a_building_name_with_no_address_in_front_of_it_is_never_claimed(string text) => Assert.Empty(Run(text));

    // ------------------------------------------------------------------------------------------------------------------ unchanged controls

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 101号室")]
    [InlineData("東京都渋谷区神南1-2-3パークビル101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 ABCタワー 3F")]
    public void D1_the_recognised_keyword_forms_keep_their_exact_span(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }
}
