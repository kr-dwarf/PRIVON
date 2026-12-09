using Privon.Detection;
using Privon.JpProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-18, D1 boundary refinement). TRIGGER-17 found, by measuring the TRIGGER-16 fix, two things the first D1 tests did not pin:
//   A. ordinary words and separate fields next to an address were absorbed as a "building" when a floor/room mark followed them ("2-8-1 会議 3階", "台風 5号", "TEL 03F",
//      a label glued to a name, "新宿ハイム 3階建て" cut in the middle of "3階建て");
//   B. a building whose KEYWORD is only the front part of its name was protected only up to the keyword ("パークハウス新宿 101号室" left "新宿 101号室" in plain text).
// Detector-level tests; the end-to-end companions are in Privon.App.Tests/JapanD1BoundaryEndToEndTests.cs. SYNTHETIC data only.
public sealed class JpD1BoundaryTests
{
    private static IReadOnlyList<DetectionCandidate> Run(string text) =>
        new JpAddressCandidateDetector().Detect(new DetectionContext(NormalizedView.Build(text)));

    private static string Slice(string text, DetectionCandidate c) => text.Substring(c.Span.Start, c.Span.Length);

    private const string Address = "東京都新宿区西新宿2-8-1";

    // ------------------------------------------------------------------------------------------------------------------ A: ordinary text is not a building

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 会議 3階")]                  // a kanji word + a floor mark: not provably a building
    [InlineData("東京都新宿区西新宿2-8-1 地下 1階")]
    [InlineData("東京都新宿区西新宿2-8-1 台風 5号")]                  // "No. 5" of a typhoon, an issue, a route ...
    [InlineData("東京都新宿区西新宿2-8-1 議案 12号を可決")]
    [InlineData("東京都新宿区西新宿2-8-1 TEL 03F")]                   // an ASCII label
    [InlineData("東京都新宿区西新宿2-8-1 ABC 12f")]
    [InlineData("東京都新宿区西新宿2-8-1 氏名山田太郎 3階")]          // a field label glued to the text after it
    [InlineData("東京都新宿区西新宿2-8-1 氏名山田太郎 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 電話番号101号室")]
    public void D1b_an_ordinary_word_or_a_glued_field_is_not_taken_as_a_building(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3階建て")]         // "3階建て" is a storey count, not a floor of this address: the mark must not be cut out of the word
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3Fax")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3号線")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3号館")]
    public void D1b_a_mark_is_never_cut_out_of_the_middle_of_a_longer_word(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }

    // ------------------------------------------------------------------------------------------------------------------ B: a keyword that is only the front part of the name

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 グランドメゾン新宿 12階")]
    [InlineData("東京都新宿区西新宿2-8-1 コーポ桜 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿ビル 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿  101号室")]
    public void D1b_the_rest_of_a_name_that_starts_with_a_building_keyword_is_part_of_the_address(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室に届けてください", "東京都新宿区西新宿2-8-1 パークハウス新宿 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室 氏名 山田太郎 電話 03-1234-5678", "東京都新宿区西新宿2-8-1 パークハウス新宿 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 3階建て", "東京都新宿区西新宿2-8-1 パークハウス")]                // the keyword part is protected as before; the storey count is not a floor
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス 新宿 101号室", "東京都新宿区西新宿2-8-1 パークハウス")]                        // a blank-separated rest is several tokens (documented limit)
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス\n新宿 101号室", "東京都新宿区西新宿2-8-1 パークハウス")]                         // a line break still ends the address
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス電話 03-1234-5678", "東京都新宿区西新宿2-8-1 パークハウス")]                    // an independent number is never a room
    public void D1b_the_continuation_stays_as_narrow_as_the_evidence(string text, string expected) =>
        Assert.Equal(expected, Slice(text, Assert.Single(Run(text))));

    // ------------------------------------------------------------------------------------------------------------------ what the first D1 fix protects stays protected

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 サニーテラス 3F")]
    [InlineData("東京都新宿区西新宿2-8-1 グランド新宿 12階")]
    [InlineData("東京都新宿区西新宿2-8-1 第一生命館 501号室")]        // a kanji-only name is claimed when the mark is a room (号室)
    [InlineData("東京都新宿区西新宿2-8-1 ハイム 5号")]                // a katakana name + "号"
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 101号室")]
    public void D1b_the_protected_forms_of_the_first_D1_fix_stay_protected(string address)
    {
        string text = "送付先 " + address;
        Assert.Equal(address, Slice(text, Assert.Single(Run(text))));
    }

    // Documented limit, pinned so a later change of it is a decision and not an accident: a kanji-only or ASCII-only name with only a floor mark (no 号室) has nothing that
    // separates it from the ordinary words above, so it is not claimed. (041-JP-TRIGGER-19: the Controller approved ONE exception, a name that ends with the building noun 館;
    // "安田生命館 12階" moved from this limit to JpD1BuildingNounTests, which also pins the candidates that were NOT added.)
    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 ABC 3F")]
    public void D1b_documented_limit_a_name_with_no_katakana_and_only_a_floor_mark_is_not_claimed(string text)
    {
        Assert.Equal(Address, Slice(text, Assert.Single(Run(text))));
    }
}
