using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.UkProductIntegration.Tests;

// PRIVON 0.4.2 (042-UK-WP01): the UK opt-in gate/owner and the pipelines composed with the Japan and U.S. packs. SYNTHETIC text only. The owner is built from
// fake choice/activation sources (no PrivonLocalStore, no DPAPI): the store-backed behaviour is covered by the App tests.
public sealed class UkOwnerTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public bool Throw;
        public CountrySettingObservation Read() => Throw ? throw new InvalidOperationException("cannot tell") : Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource
    {
        public CountryChoiceState Value = CountryChoiceState.Missing;
        public bool Throw;
        public CountryChoiceState Read() => Throw ? throw new InvalidOperationException("cannot tell") : Value;
    }

    private sealed record Rig(
        Choice UsChoice, Activation UsAct, Choice JpChoice, Activation JpAct, Choice UkChoice, Activation UkAct,
        UsGatedOptInOwner Us, JpGatedOptInOwner Jp, UkGatedOptInOwner Uk);

    private static Rig MakeRig()
    {
        var usChoice = new Choice();
        var usAct = new Activation();
        var jpChoice = new Choice();
        var jpAct = new Activation();
        var ukChoice = new Choice();
        var ukAct = new Activation();
        var us = UsGatedOptInOwner.Create(usChoice, usAct, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, jpChoice, jpAct);
        var uk = UkGatedOptInOwner.Create(us, jp, usChoice, jpChoice, ukChoice, ukAct);
        return new Rig(usChoice, usAct, jpChoice, jpAct, ukChoice, ukAct, us, jp, uk);
    }

    private static void TurnOn(Choice choice, Activation activation)
    {
        activation.Value = CountryChoiceState.On;
        choice.Value = CountrySettingObservation.AuthenticatedOn;
    }

    private const string UkText =
        "Full name: Alice Smith\nNational Insurance number: AB 12 34 56 C\nNHS number: 944 931 0475\nTel: 020 7946 0123\n" +
        "12 Acacia Road, Testville AB1 2DE\nUK passport 123456789\nSort code: 12-34-56 Account number: 12345678\nUTR: 12345 67890";

    private const string KrText = "연락처 010-1234-5678 주민번호 900101-1234567\n이메일 someone@example.com";

    private const string JpText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 03-1234-5678";

    private const string UsText = "SSN: 123-45-6789";

    private static IReadOnlyList<string> UkIds(DetectionResult result) =>
        result.Candidates.Where(c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal))
            .Select(c => c.DetectorId.Value).OrderBy(x => x, StringComparer.Ordinal).Distinct().ToList();

    private static IReadOnlyList<string> NonUk(DetectionResult result) =>
        result.Candidates.Where(c => !(c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal)))
            .OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}/{c.RiskLevel}").ToList();

    // ------------------------------------------------------------------------------------------------------------------ the gate

    [Theory]
    [InlineData(CountryChoiceState.On, UkOptInGate.OptedIn)]
    [InlineData(CountryChoiceState.Missing, UkOptInGate.NotSelected)]
    [InlineData(CountryChoiceState.Corrupt, UkOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Unauthenticated, UkOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.UnknownVersion, UkOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Off, UkOptInGate.Unverifiable)]
    public void Only_an_intact_activation_opens_the_gate(CountryChoiceState record, UkOptInGate expected) =>
        Assert.Equal(expected, UkOptInGateRules.Resolve(record));

    [Fact]
    public void The_store_country_id_is_the_enum_name()
    {
        Assert.Equal("UnitedKingdom", StoreBackedUkActivationSource.CountryId);
        Assert.Equal(StoreBackedUkActivationSource.CountryId, CountryPack.UnitedKingdom.ToString());
    }

    [Fact]
    public void An_unreadable_activation_is_unverifiable_not_an_exception_and_not_on()
    {
        var rig = MakeRig();
        rig.UkAct.Throw = true;
        Assert.Equal(UkOptInGate.Unverifiable, rig.Uk.CurrentGate());
        Assert.Same(rig.Jp.CurrentPipeline(), rig.Uk.CurrentPipeline());   // Korean / Global / Japan / U.S. keep running
        Assert.Empty(UkIds(rig.Uk.CurrentPipeline().Detect(UkText)));
    }

    // ------------------------------------------------------------------------------------------------------------------ before activation

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    [InlineData(CountryChoiceState.Off)]
    public void Without_an_intact_activation_the_pipeline_is_exactly_what_the_japan_owner_serves_and_no_uk_detector_runs(CountryChoiceState record)
    {
        var rig = MakeRig();
        rig.UkAct.Value = record;
        rig.UkChoice.Value = CountrySettingObservation.AuthenticatedOn;     // even a stray ON choice record does not open the gate

        Assert.Same(rig.Jp.CurrentPipeline(), rig.Uk.CurrentPipeline());
        Assert.Empty(UkIds(rig.Uk.CurrentPipeline().Detect(UkText)));
        Assert.Equal(0, rig.Uk.BuildCount);
    }

    [Fact]
    public void A_new_installation_serves_the_shipped_korean_and_global_pipeline()
    {
        var rig = MakeRig();
        var served = rig.Uk.CurrentPipeline().Detect(KrText + "\n" + UkText);
        var shipped = DetectionPipeline.CreateDefault().Detect(KrText + "\n" + UkText);
        Assert.Equal(
            shipped.Candidates.OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}").ToList(),
            served.Candidates.OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}").ToList());
    }

    // ------------------------------------------------------------------------------------------------------------------ after activation

    [Fact]
    public void An_intact_activation_adds_the_ten_uk_detectors_and_finds_every_uk_type_in_the_fixture()
    {
        var rig = MakeRig();
        TurnOn(rig.UkChoice, rig.UkAct);

        var result = rig.Uk.CurrentPipeline().Detect(UkText);
        string[] expected =
        [
            "uk.address", "uk.bank_account", "uk.name", "uk.nhs_number", "uk.nino", "uk.passport", "uk.phone", "uk.utr",
        ];
        Assert.Equal(expected, UkIds(result));
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.UkNationalInsurance && c.RiskLevel == RiskLevel.Level3);
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.UkHealthNumber && c.RiskLevel == RiskLevel.Level3);
    }

    [Theory]
    [InlineData(CountrySettingObservation.Missing)]
    [InlineData(CountrySettingObservation.Corrupt)]
    [InlineData(CountrySettingObservation.Unauthenticated)]
    [InlineData(CountrySettingObservation.UnknownVersion)]
    public void After_activation_only_an_authenticated_off_choice_stops_the_pack(CountrySettingObservation observation)
    {
        var rig = MakeRig();
        rig.UkAct.Value = CountryChoiceState.On;
        rig.UkChoice.Value = observation;
        Assert.NotEmpty(UkIds(rig.Uk.CurrentPipeline().Detect(UkText)));       // FAIL_TOWARD_PROTECTION
    }

    [Fact]
    public void An_authenticated_off_choice_stops_only_the_uk_pack()
    {
        var rig = MakeRig();
        rig.UkAct.Value = CountryChoiceState.On;
        rig.UkChoice.Value = CountrySettingObservation.AuthenticatedOff;

        var result = rig.Uk.CurrentPipeline().Detect(UkText + "\n" + KrText);
        Assert.Empty(UkIds(result));
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.ResidentRegistrationNumber);      // Korean protection continues
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.Email);                            // Global protection continues
    }

    [Fact]
    public void An_undefined_observation_fails_the_scan_loudly_rather_than_serving_a_guess()
    {
        var rig = MakeRig();
        rig.UkAct.Value = CountryChoiceState.On;
        rig.UkChoice.Value = (CountrySettingObservation)99;
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Uk.CurrentPipeline());
    }

    [Fact]
    public void A_choice_source_that_cannot_be_read_fails_the_scan_and_is_not_an_off()
    {
        var rig = MakeRig();
        rig.UkAct.Value = CountryChoiceState.On;
        rig.UkChoice.Throw = true;
        Assert.Throws<InvalidOperationException>(() => rig.Uk.CurrentPipeline());
    }

    // ------------------------------------------------------------------------------------------------------------------ independence of the three packs

    [Fact]
    public void Uk_alone_does_not_turn_on_the_us_or_japan_packs()
    {
        var rig = MakeRig();
        TurnOn(rig.UkChoice, rig.UkAct);

        var result = rig.Uk.CurrentPipeline().Detect(UsText + "\n" + JpText + "\n" + UkText);
        Assert.DoesNotContain(result.Candidates, c => c.PiiType == PiiType.UsSsn);
        Assert.DoesNotContain(result.Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));
        Assert.NotEmpty(UkIds(result));
    }

    [Fact]
    public void Us_alone_or_japan_alone_never_turns_on_the_uk_pack_and_is_exactly_the_lower_owner()
    {
        var rig = MakeRig();
        TurnOn(rig.UsChoice, rig.UsAct);
        Assert.Same(rig.Jp.CurrentPipeline(), rig.Uk.CurrentPipeline());
        Assert.Empty(UkIds(rig.Uk.CurrentPipeline().Detect(UsText + "\n" + UkText)));

        rig = MakeRig();
        TurnOn(rig.JpChoice, rig.JpAct);
        Assert.Same(rig.Jp.CurrentPipeline(), rig.Uk.CurrentPipeline());
        Assert.Empty(UkIds(rig.Uk.CurrentPipeline().Detect(JpText + "\n" + UkText)));
    }

    [Fact]
    public void Every_combination_of_the_three_packs_finds_exactly_its_own_values_and_each_off_switch_stops_only_its_own_pack()
    {
        string text = UsText + "\n" + JpText + "\n" + UkText + "\n" + KrText;
        for (int mask = 0; mask < 8; mask++)
        {
            bool us = (mask & 1) != 0, jp = (mask & 2) != 0, uk = (mask & 4) != 0;
            var rig = MakeRig();
            if (us) TurnOn(rig.UsChoice, rig.UsAct);
            if (jp) TurnOn(rig.JpChoice, rig.JpAct);
            if (uk) TurnOn(rig.UkChoice, rig.UkAct);

            var result = rig.Uk.CurrentPipeline().Detect(text);
            Assert.Equal(us, result.Candidates.Any(c => c.PiiType == PiiType.UsSsn));
            Assert.Equal(jp, result.Candidates.Any(c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal)));
            Assert.Equal(uk, UkIds(result).Count > 0);
            Assert.Contains(result.Candidates, c => c.PiiType == PiiType.ResidentRegistrationNumber);       // Korean and Global are present in every combination
            Assert.Contains(result.Candidates, c => c.PiiType == PiiType.Email);

            if (uk)
            {
                // Turning the UK OFF removes only the UK candidates: everything else, including the other packs', is exactly as before.
                var before = NonUk(result);
                rig.UkChoice.Value = CountrySettingObservation.AuthenticatedOff;
                var off = rig.Uk.CurrentPipeline().Detect(text);
                Assert.Empty(UkIds(off));
                var after = NonUk(off);
                if (!us) Assert.Equal(before, after);
                else Assert.All(before, b => Assert.Contains(b, after));     // with the U.S. pack on, a span both packs read is labelled by one of them; switching the UK off can only hand it to the other pack, never drop a value another pack already protected
            }
        }
    }

    [Fact]
    public void Uk_detection_never_changes_the_korean_global_us_or_japan_results_on_text_that_has_no_uk_value()
    {
        string text = UsText + "\n" + JpText + "\n" + KrText;
        foreach (var us in new[] { false, true })
        {
            foreach (var jp in new[] { false, true })
            {
                var off = MakeRig();
                var on = MakeRig();
                if (us) { TurnOn(off.UsChoice, off.UsAct); TurnOn(on.UsChoice, on.UsAct); }
                if (jp) { TurnOn(off.JpChoice, off.JpAct); TurnOn(on.JpChoice, on.JpAct); }
                TurnOn(on.UkChoice, on.UkAct);

                var a = off.Uk.CurrentPipeline().Detect(text);
                var b = on.Uk.CurrentPipeline().Detect(text);
                Assert.Equal(NonUk(a), NonUk(b));
                Assert.Empty(UkIds(b));
            }
        }
    }

    [Fact]
    public void Uk_text_mixed_with_korean_in_one_line_keeps_both_values_protected()
    {
        var rig = MakeRig();
        TurnOn(rig.UkChoice, rig.UkAct);
        string text = "주민번호 900101-1234567 / NI number: AB123456C / 전화 010-1234-5678 / Tel: 020 7946 0123";
        var result = rig.Uk.CurrentPipeline().Detect(text);
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.ResidentRegistrationNumber);
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.UkNationalInsurance);
        Assert.Equal(2, result.Candidates.Count(c => c.PiiType == PiiType.Phone));
    }

    // ------------------------------------------------------------------------------------------------------------------ pipeline reuse and robustness

    [Fact]
    public void The_pipeline_is_rebuilt_only_when_a_setting_that_matters_changes()
    {
        var rig = MakeRig();
        TurnOn(rig.UkChoice, rig.UkAct);
        var first = rig.Uk.CurrentPipeline();
        Assert.Same(first, rig.Uk.CurrentPipeline());
        Assert.Equal(1, rig.Uk.BuildCount);

        rig.UkChoice.Value = CountrySettingObservation.AuthenticatedOff;
        var off = rig.Uk.CurrentPipeline();
        Assert.NotSame(first, off);
        Assert.Equal(2, rig.Uk.BuildCount);

        TurnOn(rig.JpChoice, rig.JpAct);
        Assert.NotSame(off, rig.Uk.CurrentPipeline());
        Assert.Equal(3, rig.Uk.BuildCount);
    }

    [Fact]
    public void A_long_hostile_input_with_all_three_packs_on_is_scanned_in_bounded_time_and_korean_results_are_identical_with_the_uk_on_and_off()
    {
        string text = string.Concat(Enumerable.Repeat("0123456789 AB123456C 12 Acacia Road, Testville AB1 2DE NHS number: 944 931 0475 연락처 010-1234-5678\n", 800));
        var off = MakeRig();
        var on = MakeRig();
        TurnOn(off.UsChoice, off.UsAct); TurnOn(on.UsChoice, on.UsAct);
        TurnOn(off.JpChoice, off.JpAct); TurnOn(on.JpChoice, on.JpAct);
        TurnOn(on.UkChoice, on.UkAct);

        var sw = Stopwatch.StartNew();
        var withUk = on.Uk.CurrentPipeline().Detect(text);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), $"took {sw.Elapsed}");
        var without = off.Uk.CurrentPipeline().Detect(text);
        Assert.Equal(
            without.Candidates.Where(c => c.PiiType == PiiType.ResidentRegistrationNumber || c.PiiType == PiiType.Phone && c.DetectorId.Value == "kr.phone").Count(),
            withUk.Candidates.Where(c => c.PiiType == PiiType.ResidentRegistrationNumber || c.PiiType == PiiType.Phone && c.DetectorId.Value == "kr.phone").Count());
        Assert.NotEmpty(UkIds(withUk));
    }

    [Fact]
    public void A_disposed_owner_refuses_to_answer()
    {
        var rig = MakeRig();
        rig.Uk.Dispose();
        Assert.Throws<ObjectDisposedException>(() => rig.Uk.CurrentGate());
    }

    [Fact]
    public void The_store_backed_owner_requires_a_store()
    {
        Assert.Throws<ArgumentNullException>(() => UkGatedOptInOwner.CreateProduction(null!, null, null));
    }
}
