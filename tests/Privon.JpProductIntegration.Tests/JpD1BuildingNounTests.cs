using Privon.Detection;
using Privon.JpProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-19, D1 limited building-noun policy). TRIGGER-18 narrowed the keywordless building tail so ordinary words are not read as a building: a floor/room mark
// (階 / 号 / F / f) needed a katakana letter in the name. That left a real kanji building name with only a floor mark unprotected ("安田生命館 12階"). The Controller approved ONE
// limited extension: a kanji name that ENDS with the building noun 館 may also use the weak marks. 邸, 棟 and 寮 are candidates WITHOUT evidence and are NOT added; they are pinned
// below as limits so that adding one later is a decision, not an accident. SYNTHETIC data only.
public sealed class JpD1BuildingNounTests
{
    private static IReadOnlyList<DetectionCandidate> Run(string text) =>
        new JpAddressCandidateDetector().Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    private const string Address = "東京都新宿区西新宿2-8-1";

    // ------------------------------------------------------------------------------------------------------------------ the approved extension: a name that ends with 館

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12階")]            // the real kanji building name that TRIGGER-18 left in plain text
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12F")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 5号")]
    [InlineData("東京都新宿区西新宿2-8-1 日本橋会館 5階")]
    [InlineData("東京都新宿区西新宿2-8-1 東京会館3階")]               // no blank before the mark
    [InlineData("東京都新宿区西新宿2-8-1  新宿本館  8階")]            // two blanks
    [InlineData("東京都新宿区西新宿2-8-1 別館 2階")]
    public void D1c_a_kanji_building_name_ending_with_kan_and_a_floor_mark_is_part_of_the_address(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12階に届けてください", "東京都新宿区西新宿2-8-1 安田生命館 12階")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12階 氏名 山田太郎 電話 03-1234-5678", "東京都新宿区西新宿2-8-1 安田生命館 12階")]
    public void D1c_the_span_ends_at_the_floor_and_never_takes_the_text_after_it(string text, string expected) =>
        Assert.Equal(expected, Slice(text, Assert.Single(Run(text))));

    // ------------------------------------------------------------------------------------------------------------------ the extension does not bring the ordinary words back

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 会議 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 台風 5号")]
    [InlineData("東京都新宿区西新宿2-8-1 議案 12号を可決")]
    [InlineData("東京都新宿区西新宿2-8-1 TEL 03F")]
    [InlineData("東京都新宿区西新宿2-8-1 ABC 3F")]                      // an ambiguous ASCII name is not widened
    [InlineData("東京都新宿区西新宿2-8-1 地下 1階")]
    [InlineData("東京都新宿区西新宿2-8-1 氏名山田太郎 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 館内 3階")]                    // 館 is only a building noun at the END of the name
    [InlineData("東京都新宿区西新宿2-8-1 館山 3階")]
    public void D1c_ordinary_words_and_ambiguous_names_are_still_not_a_building(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 3階建て")]          // the mark must still end a word
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 3号線")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 3Fax")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館")]                  // no mark: nothing is claimed (unchanged)
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 03-1234-5678")]      // an independent number is never a floor
    [InlineData("東京都新宿区西新宿2-8-1\n安田生命館 12階")]             // a line break still ends the address
    public void D1c_the_word_end_rule_the_mark_requirement_and_the_line_break_still_apply(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    // ------------------------------------------------------------------------------------------------------------------ candidates without evidence: pinned as limits, NOT added

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 山田邸 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 A棟 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 東棟 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 独身寮 3階")]
    public void D1c_documented_limit_the_candidates_without_evidence_are_not_building_nouns(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    // ------------------------------------------------------------------------------------------------------------------ unchanged

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 第一生命館 501号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 サニーテラス 3F")]
    public void D1c_what_was_protected_before_stays_protected(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }
}
