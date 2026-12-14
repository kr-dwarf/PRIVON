using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.UkProductIntegration.Tests;

// PRIVON 0.4.2 (042-UK-WP01): where the UK pack and the other packs read the SAME span, the shared resolver keeps exactly one candidate and the value stays protected. SYNTHETIC text
// only. These tests record the observed cross-pack behaviour (see docs/uk-pack.md, "Cross-pack findings"); they are not a claim that one label is better than another.
public sealed class UkCrossPackTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.AuthenticatedOn;
        public CountrySettingObservation Read() => Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource
    {
        public CountryChoiceState Value = CountryChoiceState.On;
        public CountryChoiceState Read() => Value;
    }

    private static DetectionPipeline AllOn()
    {
        var us = UsGatedOptInOwner.Create(new Choice(), new Activation(), UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, new Choice(), new Choice(), new Activation());
        return UkGatedOptInOwner.Create(us, jp, new Choice(), new Choice(), new Choice(), new Activation()).CurrentPipeline();
    }

    private static DetectionPipeline UkOnly()
    {
        var us = UsGatedOptInOwner.Create(new Choice(), new Activation { Value = CountryChoiceState.Missing }, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, new Choice(), new Choice(), new Activation { Value = CountryChoiceState.Missing });
        return UkGatedOptInOwner.Create(us, jp, new Choice(), new Choice(), new Choice(), new Activation()).CurrentPipeline();
    }

    private static IReadOnlyList<DetectionCandidate> Over(DetectionResult result, string text, string value)
    {
        int at = text.IndexOf(value, StringComparison.Ordinal);
        Assert.True(at >= 0);
        return result.Candidates.Where(c => c.Span.Start < at + value.Length && at < c.Span.Start + c.Span.Length).ToList();
    }

    [Fact]
    public void A_uk_mobile_number_is_one_phone_candidate_whichever_packs_are_on()
    {
        const string text = "Call 07700 900123 now";
        foreach (var pipeline in new[] { AllOn(), UkOnly() })
        {
            var over = Over(pipeline.Detect(text), text, "07700 900123");
            var one = Assert.Single(over);
            Assert.Equal(PiiType.Phone, one.PiiType);
            Assert.Equal(RiskLevel.Level2, one.RiskLevel);
        }

        // With the UK pack off the shipped Korean detectors do not read a UK number at all: this is why the pack exists.
        Assert.Empty(Over(DetectionPipeline.CreateDefault().Detect(text), text, "07700 900123"));
    }

    // Through the whole pipeline, so that no other detector takes the date's day back in.
    [Theory]
    [InlineData("Call 01632 96012 1 Dec", "01632 96012")]
    [InlineData("Tel: 01632 96012 1 Dec 2026", "01632 96012")]
    [InlineData("Phone: +44 1632 96012 1 December", "+44 1632 96012")]
    [InlineData("Call 01632 96012 2 people", "01632 96012")]
    [InlineData("Tel: 01632 96012 1 a.m.", "01632 96012")]
    [InlineData("Phone: 01632-96012 5%", "01632-96012")]
    public void The_day_of_a_date_after_a_number_survives_every_pack(string text, string number)
    {
        foreach (var pipeline in new[] { UkOnly(), AllOn() })
        {
            var found = Assert.Single(pipeline.Detect(text).Candidates);
            Assert.Equal(number, text.Substring(found.Span.Start, found.Span.Length));
        }
    }

    [Fact]
    public void The_uk_passport_label_with_the_us_pack_on_still_yields_one_protected_candidate()
    {
        const string text = "UK passport number: 123456789";
        var over = Over(AllOn().Detect(text), text, "123456789");
        var one = Assert.Single(over);
        Assert.Equal(RiskLevel.Level3, one.RiskLevel);
        Assert.Contains(one.PiiType, new[] { PiiType.UkPassport, PiiType.UsPassport });
    }

    [Fact]
    public void A_sort_code_and_account_pair_is_one_level_3_candidate_even_when_its_digits_pass_the_card_check()
    {
        // 12-34-56 + 8 digits is 14 digits; some digit strings of that length also pass the card Luhn check. Whichever detector the resolver keeps, the pair is ONE Level 3 value.
        foreach (string account in new[] { "12345678", "00000000", "11111111", "40128888", "99999994" })
        {
            string text = $"Pay 12-34-56 {account} today";
            var over = Over(AllOn().Detect(text), text, $"12-34-56 {account}");
            var one = Assert.Single(over);
            Assert.Equal(RiskLevel.Level3, one.RiskLevel);
        }
    }

    [Fact]
    public void A_nhs_number_label_next_to_a_korean_phone_keeps_both_values_protected()
    {
        const string text = "NHS number: 944 931 0475 / 010-1234-5678";
        var result = AllOn().Detect(text);
        Assert.Single(Over(result, text, "944 931 0475"));
        Assert.Single(Over(result, text, "010-1234-5678"));
    }

    [Fact]
    public void A_ten_digit_nhs_value_is_not_read_as_a_korean_registration_number_or_a_card_when_labelled()
    {
        const string text = "NHS number: 9449310475";
        var over = Over(AllOn().Detect(text), text, "9449310475");
        var one = Assert.Single(over);
        Assert.Equal(PiiType.UkHealthNumber, one.PiiType);
        Assert.Equal(RiskLevel.Level3, one.RiskLevel);
    }

    [Fact]
    public void An_unlabelled_ten_digit_run_is_never_a_uk_value()
    {
        const string text = "ref 9449310475 and 1234567890";
        Assert.DoesNotContain(AllOn().Detect(text).Candidates, c => c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));
    }

    [Fact]
    public void A_english_name_label_with_the_us_pack_on_yields_one_candidate_per_name()
    {
        const string text = "Full name: Alice Smith";
        var over = Over(AllOn().Detect(text), text, "Alice Smith");
        Assert.Single(over);
    }
}
