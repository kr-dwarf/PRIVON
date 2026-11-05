using Privon.App;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-WP01R2.1). R2-1 (an address ending in "丁目" absorbed the independent value that followed it) and R2-2 (an address extension skipped over other
// fields), observed through the REAL chain: pipeline -> resolver -> ContextRiskAdjuster -> trust -> base policy -> category policy -> alias assignment -> replacement.
// SYNTHETIC data only.
public sealed class JapanWp01R21EndToEndTests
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

    private static DetectionPipeline PipelineFor(bool japanOn, bool usOn)
    {
        var usChoice = new Choice();
        var us = UsGatedOptInOwner.Create(usChoice, new Activation(usOn ? CountryChoiceState.On : CountryChoiceState.Missing), UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, new Choice(), new Activation(japanOn ? CountryChoiceState.On : CountryChoiceState.Missing));
        return jp.CurrentPipeline();
    }

    private sealed record Final(string Input, string Text, IReadOnlyList<AliasAssignment> Assignments)
    {
        public IEnumerable<AliasAssignment> Of(string detectorId) =>
            Assignments.Where(a => a.Decision.Candidate.Candidate.DetectorId.Value == detectorId);

        public AliasAssignment Single(string detectorId) => Assert.Single(Of(detectorId));

        public string Slice(AliasAssignment a) =>
            Input.Substring(a.Decision.Candidate.Candidate.Span.Start, a.Decision.Candidate.Candidate.Span.Length);
    }

    private static Final Run(string input, bool japanOn = true, bool usOn = false, ProtectionCategorySettings? settings = null)
    {
        var processor = new ClipboardPrivacyProcessor(
            PipelineFor(japanOn, usOn), new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(settings ?? ProtectionCategorySettings.AllOn));
        var (_, assignments) = processor.ProcessWithAssignments(Target, new ClipboardTextSnapshot(1, true, input));
        assignments ??= [];
        return new Final(input, AliasReplacer.Apply(input, assignments), assignments);
    }

    private static readonly ProtectionCategorySettings AllOn = ProtectionCategorySettings.AllOn;
    private static readonly ProtectionCategorySettings AddressOff = ProtectionCategorySettings.AllOn with { AddressEnabled = false };
    private static readonly ProtectionCategorySettings NameOff = ProtectionCategorySettings.AllOn with { NameEnabled = false };

    private const string Chome = "東京都新宿区西新宿2丁目";

    // ============================================================================================================================ R2-1

    [Fact]
    public void R21_card_after_chome_the_address_is_protected_and_the_card_asks()
    {
        string input = $"{Chome} 4111-1111-1111-1111";
        foreach (var settings in new[] { AllOn, AddressOff })
        {
            var r = Run(input, settings: settings);
            var address = r.Single("jp.address");
            Assert.Equal(Chome, r.Slice(address));
            Assert.Equal(settings.AddressEnabled ? CandidateDisposition.Protect : CandidateDisposition.Bypass, address.Decision.Disposition);
            var card = r.Single("global.card");
            Assert.Equal("4111-1111-1111-1111", r.Slice(card));
            Assert.Equal(CandidateDisposition.NeedsDecision, card.Decision.Disposition);
        }

        Assert.Equal("[주소1] 4111-1111-1111-1111", Run(input).Text);
    }

    [Fact]
    public void R21_bank_account_after_chome_with_its_real_context_the_address_is_protected_and_the_account_asks()
    {
        // The Korean bank detector reads a grouped number only with an account keyword in range; "계좌번호" after the number is such a context.
        string input = $"{Chome} 110-123-456789 계좌번호";
        foreach (var settings in new[] { AllOn, AddressOff })
        {
            var r = Run(input, settings: settings);
            var address = r.Single("jp.address");
            Assert.Equal(Chome, r.Slice(address));
            Assert.Equal(settings.AddressEnabled ? CandidateDisposition.Protect : CandidateDisposition.Bypass, address.Decision.Disposition);
            var bank = r.Single("kr.bank_account");
            Assert.Equal("110-123-456789", r.Slice(bank));
            Assert.Equal(CandidateDisposition.NeedsDecision, bank.Decision.Disposition);
        }
    }

    [Fact]
    public void R21_unlabelled_grouped_number_after_chome_is_not_half_absorbed()
    {
        string input = $"{Chome} 110-123-456789";
        var r = Run(input);
        Assert.Equal(Chome, r.Slice(r.Single("jp.address")));
        Assert.Equal($"[주소1] 110-123-456789", r.Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R21_us_ssn_after_chome_us_off_leaves_it_untouched_us_on_asks_and_the_address_is_protected_either_way(bool usOn)
    {
        string input = $"{Chome} 123-45-6789";
        foreach (var settings in new[] { AllOn, AddressOff })
        {
            var r = Run(input, usOn: usOn, settings: settings);
            var address = r.Single("jp.address");
            Assert.Equal(Chome, r.Slice(address));
            Assert.Equal(settings.AddressEnabled ? CandidateDisposition.Protect : CandidateDisposition.Bypass, address.Decision.Disposition);
            if (usOn)
            {
                var ssn = r.Single("us.ssn");
                Assert.Equal("123-45-6789", r.Slice(ssn));
                Assert.Equal(CandidateDisposition.NeedsDecision, ssn.Decision.Disposition);
            }
            else
            {
                Assert.Empty(r.Of("us.ssn"));
                Assert.Contains("123-45-6789", r.Text);                                  // the U.S. pack is OFF: nothing protects it, and the address never swallowed it
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void R21_us_phone_after_chome(bool usOn)
    {
        string input = $"{Chome} 202-555-0123";
        foreach (var settings in new[] { AllOn, AddressOff })
        {
            var r = Run(input, usOn: usOn, settings: settings);
            var address = r.Single("jp.address");
            Assert.Equal(Chome, r.Slice(address));
            Assert.Equal(settings.AddressEnabled ? CandidateDisposition.Protect : CandidateDisposition.Bypass, address.Decision.Disposition);
            if (usOn)
            {
                Assert.Equal(CandidateDisposition.Protect, r.Single("us.phone").Decision.Disposition);
                Assert.DoesNotContain("202-555-0123", r.Text);                           // Address OFF must not leave the phone behind
            }
            else
            {
                Assert.Contains("202-555-0123", r.Text);
            }
        }
    }

    [Fact]
    public void R21_with_japan_off_the_other_values_are_exactly_what_the_shipped_pipeline_finds()
    {
        string input = $"{Chome} 4111-1111-1111-1111";
        var off = Run(input, japanOn: false);
        Assert.Empty(off.Of("jp.address"));
        Assert.Equal(CandidateDisposition.NeedsDecision, off.Single("global.card").Decision.Disposition);
    }

    [Fact]
    public void R21_the_tail_of_a_preceding_phone_is_not_taken_into_the_address()
    {
        string input = "Phone: 202-555-0123 東京都新宿区西新宿2丁目";
        var r = Run(input, usOn: true);
        Assert.Equal(Chome, r.Slice(r.Single("jp.address")));
        Assert.Equal(CandidateDisposition.Protect, r.Single("us.phone").Decision.Disposition);
        Assert.Equal("Phone: [전화번호1] [주소1]", r.Text);
    }

    // ============================================================================================================================ R2-2

    private const string R22 = "東京都新宿区西新宿2-8-1 氏名 山田太郎 電話 1234-5678";

    [Fact]
    public void R22_japan_on_address_on_name_on()
    {
        var r = Run(R22, settings: AllOn);
        Assert.Equal("東京都新宿区西新宿2-8-1", r.Slice(r.Single("jp.address")));
        var name = r.Single("jp.name");
        Assert.Equal("山田太郎", r.Slice(name));
        Assert.Equal(CandidateDisposition.Protect, name.Decision.Disposition);
        Assert.Equal("[주소1] 氏名 [이름1] 電話 1234-5678", r.Text);
    }

    [Fact]
    public void R22_japan_on_address_off_name_on_the_structured_name_is_still_protected()
    {
        var r = Run(R22, settings: AddressOff);
        Assert.Equal(CandidateDisposition.Bypass, r.Single("jp.address").Decision.Disposition);
        Assert.Equal(CandidateDisposition.Protect, r.Single("jp.name").Decision.Disposition);
        Assert.Equal("東京都新宿区西新宿2-8-1 氏名 [이름1] 電話 1234-5678", r.Text);
    }

    [Fact]
    public void R22_japan_on_address_on_name_off()
    {
        var r = Run(R22, settings: NameOff);
        Assert.Equal(CandidateDisposition.Protect, r.Single("jp.address").Decision.Disposition);
        Assert.Equal(CandidateDisposition.Bypass, r.Single("jp.name").Decision.Disposition);
        Assert.Equal("[주소1] 氏名 山田太郎 電話 1234-5678", r.Text);
    }

    [Fact]
    public void R22_korean_and_global_protection_is_kept_in_the_same_text()
    {
        string input = R22 + " 連絡先 010-1234-5678 メール user@example.test 901231-1234567";
        foreach (var settings in new[] { AllOn, AddressOff, NameOff })
        {
            var r = Run(input, settings: settings);
            Assert.Equal("東京都新宿区西新宿2-8-1", r.Slice(r.Single("jp.address")));
            Assert.Equal(CandidateDisposition.Protect, r.Single("kr.phone").Decision.Disposition);
            Assert.Equal(CandidateDisposition.Protect, r.Single("global.email").Decision.Disposition);
            Assert.Equal(CandidateDisposition.NeedsDecision, r.Single("kr.rrn").Decision.Disposition);
            Assert.DoesNotContain("010-1234-5678", r.Text);
            Assert.DoesNotContain("user@example.test", r.Text);
        }
    }

    [Fact]
    public void R22_a_legitimate_blank_separated_address_is_still_protected_as_one_address()
    {
        foreach (string address in new[] { "東京都 新宿区 西新宿2-8-1", "東京都新宿区西新宿2-8-1 パークビル 101号室", "東京都新宿区西新宿2丁目8番1号  10号室" })
        {
            var r = Run("送付先 " + address);
            Assert.Equal(address, r.Slice(r.Single("jp.address")));
            Assert.Equal("送付先 [주소1]", r.Text);
        }
    }
}
