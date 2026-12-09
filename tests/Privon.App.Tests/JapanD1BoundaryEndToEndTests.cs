using Privon.App;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-18, D1 boundary refinement). The real chain (pipeline -> resolver -> ContextRiskAdjuster -> trust -> base policy -> category policy -> alias
// assignment -> replacement) for the two things TRIGGER-17 found in the first D1 fix: (A) ordinary text next to an address replaced as if it were a building, and (B) the rest of a
// building name left in plain text when only the front part of the name is a building keyword. Both directions are checked on the rewritten text. SYNTHETIC data only.
public sealed class JapanD1BoundaryEndToEndTests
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

    // ------------------------------------------------------------------------------------------------------------------ A: ordinary text is not replaced

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 会議 3階", "[주소1] 会議 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 台風 5号", "[주소1] 台風 5号")]
    [InlineData("東京都新宿区西新宿2-8-1 議案 12号を可決", "[주소1] 議案 12号を可決")]
    [InlineData("東京都新宿区西新宿2-8-1 TEL 03F", "[주소1] TEL 03F")]
    [InlineData("東京都新宿区西新宿2-8-1 氏名山田太郎 3階", "[주소1] 氏名山田太郎 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3階建て", "[주소1] 新宿ハイム 3階建て")]
    public void D1b_ordinary_text_next_to_an_address_is_not_replaced(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    // ------------------------------------------------------------------------------------------------------------------ B: nothing of a keyword-prefixed building stays in plain text

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 グランドメゾン新宿 12階", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 コーポ桜 3階", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室に届けてください", "[주소1]に届けてください")]
    public void D1b_the_rest_of_a_keyword_prefixed_building_name_is_protected(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    // ------------------------------------------------------------------------------------------------------------------ controls: what was protected, and what must stay as it was

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 第一生命館 501号室", "[주소1]")]
    public void D1b_the_protected_forms_stay_protected(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Theory]
    [InlineData("氏名 山田太郎 電話 03-1234-5678 住所 東京都新宿区西新宿2-8-1 パークハウス新宿 101号室", "氏名 [이름1] 電話 [전화번호1] 住所 [주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室 氏名 山田太郎 電話 03-1234-5678", "[주소1] 氏名 [이름1] 電話 [전화번호1]")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室 氏名 山田太郎 電話 03-1234-5678", "[주소1] 氏名 [이름1] 電話 [전화번호1]")]
    public void D1b_a_name_and_a_phone_after_the_address_keep_their_own_protection(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Fact]
    public void D1b_B1_the_known_expected_result_is_unchanged() =>
        Assert.Equal("[주소1] 氏名 [이름1] 電話 1234-5678", Rewrite("東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678"));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    public void D1b_with_Japan_off_nothing_is_protected_as_before(string input) => Assert.Equal(input, Rewrite(input, japanOn: false));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークハウス新宿 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室")]
    public void D1b_with_the_address_category_off_the_text_is_not_rewritten(string input) =>
        Assert.Equal(input, Rewrite(input, settings: ProtectionCategorySettings.AllOn with { AddressEnabled = false }));
}
