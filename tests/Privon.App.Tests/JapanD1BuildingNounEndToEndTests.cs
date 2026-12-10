using Privon.App;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-19, D1 limited building-noun policy). The real chain for the ONE approved extension (a kanji name that ends with the building noun 館 may use the weak
// floor marks) and for everything that must stay as it was. SYNTHETIC data only.
public sealed class JapanD1BuildingNounEndToEndTests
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

    private static string Rewrite(string input, bool japanOn = true, ProtectionCategorySettings? settings = null)
    {
        var usChoice = new Choice();
        var us = UsGatedOptInOwner.Create(usChoice, new Activation(CountryChoiceState.Missing), UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, new Choice(), new Activation(japanOn ? CountryChoiceState.On : CountryChoiceState.Missing));
        var processor = new ClipboardPrivacyProcessor(
            jp.CurrentPipeline(), new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(settings ?? ProtectionCategorySettings.AllOn));
        var (_, assignments) = processor.ProcessWithAssignments(Target, new ClipboardTextSnapshot(1, true, input));
        return AliasReplacer.Apply(input, assignments ?? []);
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12階", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12F", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 日本橋会館 5階", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12階に届けてください", "[주소1]に届けてください")]
    [InlineData("氏名 山田太郎 電話 03-1234-5678 住所 東京都新宿区西新宿2-8-1 安田生命館 12階", "氏名 [이름1] 電話 [전화번호1] 住所 [주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 12階 氏名 山田太郎 電話 03-1234-5678", "[주소1] 氏名 [이름1] 電話 [전화번호1]")]
    public void D1c_a_kanji_building_ending_with_kan_is_protected_with_its_floor(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 会議 3階", "[주소1] 会議 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 台風 5号", "[주소1] 台風 5号")]
    [InlineData("東京都新宿区西新宿2-8-1 議案 12号を可決", "[주소1] 議案 12号を可決")]
    [InlineData("東京都新宿区西新宿2-8-1 TEL 03F", "[주소1] TEL 03F")]
    [InlineData("東京都新宿区西新宿2-8-1 ABC 3F", "[주소1] ABC 3F")]
    [InlineData("東京都新宿区西新宿2-8-1 館内 3階", "[주소1] 館内 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館 3階建て", "[주소1] 安田生命館 3階建て")]
    [InlineData("東京都新宿区西新宿2-8-1 安田生命館", "[주소1] 安田生命館")]
    public void D1c_the_ordinary_text_and_the_unmarked_name_are_not_replaced(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 山田邸 3階", "[주소1] 山田邸 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 A棟 3階", "[주소1] A棟 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 独身寮 3階", "[주소1] 独身寮 3階")]
    public void D1c_documented_limit_the_candidates_without_evidence_are_not_added(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 第一生命館 501号室", "[주소1]")]
    public void D1c_what_was_protected_before_stays_protected(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Fact]
    public void D1c_B1_the_known_expected_result_is_unchanged() =>
        Assert.Equal("[주소1] 氏名 [이름1] 電話 1234-5678", Rewrite("東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678"));

    [Fact]
    public void D1c_with_Japan_off_nothing_is_protected_as_before()
    {
        const string input = "東京都新宿区西新宿2-8-1 安田生命館 12階";
        Assert.Equal(input, Rewrite(input, japanOn: false));
    }

    [Fact]
    public void D1c_with_the_address_category_off_the_text_is_not_rewritten()
    {
        const string input = "東京都新宿区西新宿2-8-1 安田生命館 12階";
        Assert.Equal(input, Rewrite(input, settings: ProtectionCategorySettings.AllOn with { AddressEnabled = false }));
    }
}
