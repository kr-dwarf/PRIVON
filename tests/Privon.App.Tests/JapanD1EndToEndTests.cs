using Privon.App;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-TRIGGER-16, D1). A building name without a recognised building keyword, and the room after it, stayed in plain text next to a protected address.
// Observed through the REAL chain (pipeline -> resolver -> ContextRiskAdjuster -> trust -> base policy -> category policy -> alias assignment -> replacement), exactly as the
// clipboard would be rewritten. Both directions are pinned: no part of the address stays in plain text, and the surrounding text is never swallowed. SYNTHETIC data only.
public sealed class JapanD1EndToEndTests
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

    // ------------------------------------------------------------------------------------------------------------------ the reproduced case and its spacing variants

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室", "[주소1]")]                // D1 exactly as reproduced in the Windows QA
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1新宿ハイム101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1　新宿ハイム　101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1  新宿ハイム  101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 3階", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 サニーテラス 3F", "[주소1]")]
    [InlineData("東京都新宿区西新宿2丁目8番1号 サニーテラス 202号室", "[주소1]")]
    public void D1_no_part_of_the_address_stays_in_plain_text(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    // ------------------------------------------------------------------------------------------------------------------ with a name and a phone number

    [Theory]
    [InlineData("氏名 山田太郎 電話 03-1234-5678 住所 東京都新宿区西新宿2-8-1 新宿ハイム 101号室", "氏名 [이름1] 電話 [전화번호1] 住所 [주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室 氏名 山田太郎 電話 03-1234-5678", "[주소1] 氏名 [이름1] 電話 [전화번호1]")]
    public void D1_a_name_and_a_phone_next_to_the_address_keep_their_own_protection(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    // ------------------------------------------------------------------------------------------------------------------ the surrounding text is never swallowed

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 101号室に届けてください", "[주소1]に届けてください")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム", "[주소1] 新宿ハイム")]
    [InlineData("東京都新宿区西新宿2-8-1 新宿ハイム 03-1234-5678", "[주소1] 新宿ハイム [전화번호1]")]
    [InlineData("東京都新宿区西新宿2-8-1 に行きます 3階", "[주소1] に行きます 3階")]
    [InlineData("東京都新宿区西新宿2-8-1 備考 101号室", "[주소1] 備考 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1 備考 これは文章です 2-3", "[주소1] 備考 これは文章です 2-3")]
    public void D1_the_text_around_the_address_is_not_replaced(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Theory]
    [InlineData("新宿ハイム 101号室")]
    [InlineData("新宿ハイムは駅から徒歩5分の人気物件です。")]
    [InlineData("サニーテラス 202号室に引っ越します")]
    public void D1_a_building_name_that_has_no_address_in_front_of_it_is_left_alone(string input) => Assert.Equal(input, Rewrite(input));

    // ------------------------------------------------------------------------------------------------------------------ unchanged: B1, line breaks, controls, switches

    [Fact]
    public void D1_B1_the_known_expected_result_is_unchanged()
    {
        // B1 (Windows QA): "1234-5678" after a phone label is not protected here (EXPECTED, outside this change).
        Assert.Equal("[주소1] 氏名 [이름1] 電話 1234-5678", Rewrite("東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678"));
    }

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1\n新宿ハイム 101号室", "[주소1]\n新宿ハイム 101号室")]
    [InlineData("東京都新宿区西新宿2-8-1\nパークビル 101号室", "[주소1]\nパークビル 101号室")]
    public void D1_an_address_is_never_extended_across_a_line_break(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Theory]
    [InlineData("東京都新宿区西新宿2-8-1 パークビル 101号室", "[주소1]")]
    [InlineData("東京都新宿区西新宿2-8-1 101号室", "[주소1]")]
    public void D1_the_recognised_keyword_forms_are_unchanged(string input, string expected) => Assert.Equal(expected, Rewrite(input));

    [Fact]
    public void D1_with_Japan_off_nothing_is_protected_as_before()
    {
        const string input = "東京都新宿区西新宿2-8-1 新宿ハイム 101号室";
        Assert.Equal(input, Rewrite(input, japanOn: false));
    }

    [Fact]
    public void D1_with_the_address_category_off_the_text_is_not_rewritten()
    {
        const string input = "東京都新宿区西新宿2-8-1 新宿ハイム 101号室";
        Assert.Equal(input, Rewrite(input, settings: ProtectionCategorySettings.AllOn with { AddressEnabled = false }));
    }
}
