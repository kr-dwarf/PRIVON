using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.6 (AU-WP01): the Australia opt-in gate/owner, the pipelines composed with the other six packs, and where packs read the same text. SYNTHETIC text only. The owner is
// built from fake choice/activation sources (no PrivonLocalStore, no DPAPI): the store-backed behaviour is covered by the App tests. Expected results come from docs/au-pack.md.
public sealed class AuOwnerTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public CountrySettingObservation Read() => Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource, IAuActivationSource
    {
        public CountryChoiceState Value = CountryChoiceState.Missing;
        public bool Throw;
        public CountryChoiceState Read() => Throw ? throw new InvalidOperationException("cannot tell") : Value;
    }

    private sealed class Pack
    {
        public Choice Choice { get; } = new();
        public Activation Activation { get; } = new();

        public void TurnOn()
        {
            Activation.Value = CountryChoiceState.On;
            Choice.Value = CountrySettingObservation.AuthenticatedOn;
        }
    }

    private sealed record Rig(Pack Us, Pack Jp, Pack Uk, Pack Br, Pack In, Pack Ca, Pack Au, CaGatedOptInOwner CaOwner, AuGatedOptInOwner AuOwner);

    private static Rig MakeRig()
    {
        var us = new Pack();
        var jp = new Pack();
        var uk = new Pack();
        var br = new Pack();
        var india = new Pack();
        var canada = new Pack();
        var australia = new Pack();
        var usOwner = UsGatedOptInOwner.Create(us.Choice, us.Activation, UsAuthoritySet.Production);
        var jpOwner = JpGatedOptInOwner.Create(usOwner, us.Choice, jp.Choice, jp.Activation);
        var ukOwner = UkGatedOptInOwner.Create(usOwner, jpOwner, us.Choice, jp.Choice, uk.Choice, uk.Activation);
        var brOwner = BrGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, br.Activation);
        var inOwner = InGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, india.Choice, india.Activation);
        var caOwner = CaGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, inOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, india.Choice, canada.Choice, canada.Activation);
        var auOwner = AuGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, inOwner, caOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, india.Choice, canada.Choice, australia.Choice, australia.Activation);
        return new Rig(us, jp, uk, br, india, canada, australia, caOwner, auOwner);
    }

    private const string AuText = "Full name: Jane Citizen\nTFN: 123 456 782\nMedicare: 2123 45670 1\nPassport: N1234567\nTel: 0412 345 678\n45 George St, Sydney NSW 2000";
    private const string CaText = "Full name: Marie Tremblay\nSIN: 123 456 782\nTel: +1 416 555 0199\nPassport: AB123456\n123 Main St, Toronto ON M5V 2T6";
    private const string KrText = "연락처 010-1234-5678 주민번호 900101-1234567\n이메일 someone@example.com";
    private const string UkText = "National Insurance number: AB 12 34 56 C\nTel: 020 7946 0123";

    private static bool IsAustralia(DetectionCandidate c) => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("au.", StringComparison.Ordinal);

    [Theory]
    [InlineData(CountryChoiceState.On, AuOptInGate.OptedIn)]
    [InlineData(CountryChoiceState.Missing, AuOptInGate.NotSelected)]
    [InlineData(CountryChoiceState.Corrupt, AuOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Unauthenticated, AuOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.UnknownVersion, AuOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Off, AuOptInGate.Unverifiable)]
    public void Only_an_intact_activation_opens_the_gate(CountryChoiceState record, AuOptInGate expected) =>
        Assert.Equal(expected, AuOptInGateRules.Resolve(record));

    [Fact]
    public void The_store_country_id_is_the_enum_name()
    {
        Assert.Equal("Australia", StoreBackedAuActivationSource.CountryId);
        Assert.Equal(StoreBackedAuActivationSource.CountryId, CountryPack.Australia.ToString());
        Assert.Equal(6, (int)CountryPack.Australia);
        foreach (var other in new[] { CountryPack.UnitedStates, CountryPack.Japan, CountryPack.UnitedKingdom, CountryPack.Brazil, CountryPack.India, CountryPack.Canada })
        {
            Assert.NotEqual("Australia", other.ToString());
        }
    }

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    [InlineData(CountryChoiceState.Off)]
    public void Without_an_intact_activation_the_pipeline_is_exactly_the_layer_below_and_no_australia_detector_runs(CountryChoiceState record)
    {
        var rig = MakeRig();
        rig.Au.Activation.Value = record;
        rig.Au.Choice.Value = CountrySettingObservation.AuthenticatedOn;     // a stray ON choice record does not open the gate

        Assert.Same(rig.CaOwner.CurrentPipeline(), rig.AuOwner.CurrentPipeline());
        Assert.DoesNotContain(rig.AuOwner.CurrentPipeline().Detect(AuText).Candidates, IsAustralia);
        Assert.Equal(0, rig.AuOwner.BuildCount);
    }

    [Fact]
    public void An_unreadable_activation_is_unverifiable_not_an_exception()
    {
        var rig = MakeRig();
        rig.Au.Activation.Throw = true;
        Assert.Equal(AuOptInGate.Unverifiable, rig.AuOwner.CurrentGate());
        Assert.Same(rig.CaOwner.CurrentPipeline(), rig.AuOwner.CurrentPipeline());
    }

    [Theory]
    [InlineData(CountrySettingObservation.Missing)]
    [InlineData(CountrySettingObservation.UnknownVersion)]
    [InlineData(CountrySettingObservation.Corrupt)]
    [InlineData(CountrySettingObservation.Unauthenticated)]
    [InlineData(CountrySettingObservation.AuthenticatedOn)]
    public void With_an_activation_only_an_intact_Off_stops_the_pack(CountrySettingObservation choice)
    {
        var rig = MakeRig();
        rig.Au.Activation.Value = CountryChoiceState.On;
        rig.Au.Choice.Value = choice;
        Assert.Contains(rig.AuOwner.CurrentPipeline().Detect(AuText).Candidates, IsAustralia);          // FAIL_TOWARD_PROTECTION: anything but an authenticated Off runs

        rig.Au.Choice.Value = CountrySettingObservation.AuthenticatedOff;
        Assert.DoesNotContain(rig.AuOwner.CurrentPipeline().Detect(AuText).Candidates, IsAustralia);
    }

    [Fact]
    public void The_pipeline_is_cached_per_combination_and_rebuilt_only_when_the_combination_changes()
    {
        var rig = MakeRig();
        rig.Au.TurnOn();
        var first = rig.AuOwner.CurrentPipeline();
        Assert.Same(first, rig.AuOwner.CurrentPipeline());
        Assert.Equal(1, rig.AuOwner.BuildCount);

        rig.Ca.TurnOn();
        var second = rig.AuOwner.CurrentPipeline();
        Assert.NotSame(first, second);
        Assert.Equal(2, rig.AuOwner.BuildCount);
        Assert.Same(second, rig.AuOwner.CurrentPipeline());
    }

    [Fact]
    public void Australia_alone_reads_australian_values_and_nothing_of_the_other_packs()
    {
        var rig = MakeRig();
        rig.Au.TurnOn();
        var pipeline = rig.AuOwner.CurrentPipeline();

        var found = pipeline.Detect(AuText).Candidates.Where(IsAustralia).Select(c => c.DetectorId!.Value).Distinct().Order().ToList();
        Assert.Equal(["au.address", "au.medicare", "au.name", "au.passport", "au.phone", "au.tfn"], found);

        Assert.DoesNotContain(pipeline.Detect(CaText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal));
        Assert.DoesNotContain(pipeline.Detect(UkText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));
        Assert.Contains(pipeline.Detect(KrText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("kr.", StringComparison.Ordinal));   // Korean detection stays on
    }

    [Fact]
    public void Australia_off_and_canada_on_reads_no_australian_value_and_canada_is_unchanged()
    {
        var rig = MakeRig();
        rig.Ca.TurnOn();
        var withoutAu = rig.AuOwner.CurrentPipeline();
        Assert.Same(rig.CaOwner.CurrentPipeline(), withoutAu);
        Assert.DoesNotContain(withoutAu.Detect(AuText).Candidates, IsAustralia);
        Assert.Contains(withoutAu.Detect(CaText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal));
    }

    private static DetectionPipeline AllSevenOn(Rig rig)
    {
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        rig.In.TurnOn();
        rig.Ca.TurnOn();
        rig.Au.TurnOn();
        return rig.AuOwner.CurrentPipeline();
    }

    [Fact]
    public void With_every_pack_on_each_packs_own_values_are_still_found_and_nothing_is_lowered()
    {
        var rig = MakeRig();
        var all = AllSevenOn(rig);

        Assert.Contains(all.Detect(AuText).Candidates, IsAustralia);
        Assert.Contains(all.Detect(CaText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal));
        Assert.Contains(all.Detect(UkText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));
        Assert.Contains(all.Detect(KrText).Candidates, c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("kr.", StringComparison.Ordinal));

        Assert.Contains(all.Detect(CaText).Candidates, c => c.PiiType == PiiType.CaSocialInsurance);
    }

    // Adding Australia to a pipeline that already has Canada changes nothing Canada found: its candidates, spans and levels are the same (Australia lowers nothing).
    [Fact]
    public void Turning_australia_on_beside_canada_leaves_every_canadian_candidate_as_it_was()
    {
        string Shape(DetectionPipeline p, string text) => string.Join(";", p.Detect(text).Candidates.OrderBy(c => c.Span.Start).ThenBy(c => c.DetectorId!.Value)
            .Select(c => $"{c.DetectorId!.Value}@{c.Span.Start}+{c.Span.Length}/{c.RiskLevel}"));

        var canadaOnly = MakeRig();
        canadaOnly.Ca.TurnOn();
        var both = MakeRig();
        both.Ca.TurnOn();
        both.Au.TurnOn();

        foreach (var text in new[]
        {
            CaText, KrText, UkText, "Hello team, Full name: Marie Tremblay. Thanks!", "Hello team, On 12 March, 123 Main St, Toronto ON M5V 2T6 Thanks!",
            "Hello team, Health card number 1234567890 ON file Thanks!", "Hello team, Driver's licence: A1234-56789-01234 12 March Thanks!", "Tel: (416) 555-0199 SIN: 046 454 286",
        })
        {
            var before = Shape(canadaOnly.AuOwner.CurrentPipeline(), text);
            var after = Shape(both.AuOwner.CurrentPipeline(), text);
            Assert.True(
                after.Split(';', StringSplitOptions.RemoveEmptyEntries).Where(x => !x.StartsWith("au.", StringComparison.Ordinal)).SequenceEqual(before.Split(';', StringSplitOptions.RemoveEmptyEntries)),
                $"{text}\nbefore: {before}\nafter:  {after}");
        }
    }

    [Fact]
    public void A_grouped_number_that_passes_both_the_sin_and_the_tfn_check_is_one_question()
    {
        var rig = MakeRig();
        var all = AllSevenOn(rig);
        const string text = "ref 123 456 782 end";

        var candidates = all.Detect(text).Candidates.Where(c => c.DetectorId.HasValue && (IsAustralia(c) || c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal))).ToList();
        var kept = Assert.Single(candidates);
        Assert.Equal("ca.sin", kept.DetectorId!.Value);                                  // the lower rank (46 before 47) is the one the resolver keeps
        Assert.Equal(RiskLevel.Level1, kept.RiskLevel);

        var australiaOnly = MakeRig();
        australiaOnly.Au.TurnOn();
        var only = Assert.Single(australiaOnly.AuOwner.CurrentPipeline().Detect(text).Candidates, IsAustralia);
        Assert.Equal("au.tfn", only.DetectorId!.Value);
    }

    [Fact]
    public void The_text_around_a_name_and_the_canada_boundary_results_are_the_same_with_every_pack_on()
    {
        var rig = MakeRig();
        var all = AllSevenOn(rig);

        foreach (var (text, value) in new[]
        {
            ("Hello team, Full name: Jane Citizen. Thanks!", "Jane Citizen"),
            ("Hello team, Full name: Rahul Sharma. Thanks!", "Rahul Sharma"),
            ("Hello team, Full name: Marie Tremblay. Thanks!", "Marie Tremblay"),
        })
        {
            var names = all.Detect(text).Candidates.Where(c => c.PiiType == PiiType.Name).ToList();
            Assert.NotEmpty(names);
            Assert.All(names, c => Assert.Equal(value, text.Substring(c.Span.Start, c.Span.Length)));
        }

        const string address = "Hello team, On 12 March, 123 Main St, Toronto ON M5V 2T6 Thanks!";
        var addresses = all.Detect(address).Candidates.Where(c => c.PiiType == PiiType.Address).ToList();
        Assert.All(addresses, c => Assert.Equal("123 Main St, Toronto ON M5V 2T6", address.Substring(c.Span.Start, c.Span.Length)));
    }
}
