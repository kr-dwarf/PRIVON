using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;

namespace Privon.JpProductIntegration.Tests;

// PRIVON 0.4.1 (041-JP-WP01): the Japan opt-in gate/owner and the composed pipelines. SYNTHETIC text only.
public sealed class JpOwnerTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public bool Throw;
        public CountrySettingObservation Read() => Throw ? throw new InvalidOperationException("cannot tell") : Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource
    {
        public CountryChoiceState Value = CountryChoiceState.Missing;
        public bool Throw;
        public CountryChoiceState Read() => Throw ? throw new InvalidOperationException("cannot tell") : Value;
    }

    private sealed record Rig(
        Choice UsChoice, Activation UsActivation, Choice JpChoice, Activation JpActivation, UsGatedOptInOwner Us, JpGatedOptInOwner Jp);

    private static Rig MakeRig()
    {
        var usChoice = new Choice();
        var usAct = new Activation();
        var jpChoice = new Choice();
        var jpAct = new Activation();
        var us = UsGatedOptInOwner.Create(usChoice, usAct, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, usChoice, jpChoice, jpAct);
        return new Rig(usChoice, usAct, jpChoice, jpAct, us, jp);
    }

    private const string Everything =
        "氏名：山田 太郎\nマイナンバー：123456789018\n電話 03-1234-5678\n住所 東京都千代田区千代田1-1\n旅券番号：TK1234567\n口座番号：7654321";

    private static IReadOnlyList<string> JpIds(DetectionResult result) =>
        result.Candidates.Where(c => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal))
            .Select(c => c.DetectorId.Value).OrderBy(x => x, StringComparer.Ordinal).ToList();

    private static IReadOnlyList<string> Describe(DetectionResult result) =>
        result.Candidates.OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}/{c.RiskLevel}").ToList();

    // ------------------------------------------------------------------------------------------------------------------ the gate

    [Theory]
    [InlineData(CountryChoiceState.On, JpOptInGate.OptedIn)]
    [InlineData(CountryChoiceState.Missing, JpOptInGate.NotSelected)]
    [InlineData(CountryChoiceState.Corrupt, JpOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Unauthenticated, JpOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.UnknownVersion, JpOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Off, JpOptInGate.Unverifiable)]
    public void Only_an_intact_activation_opens_the_gate(CountryChoiceState record, JpOptInGate expected) =>
        Assert.Equal(expected, JpOptInGateRules.Resolve(record));

    [Fact]
    public void An_unreadable_activation_is_unverifiable_not_an_exception_and_not_on()
    {
        var rig = MakeRig();
        rig.JpActivation.Throw = true;
        Assert.Equal(JpOptInGate.Unverifiable, rig.Jp.CurrentGate());
        Assert.Same(rig.Us.CurrentPipeline(), rig.Jp.CurrentPipeline());   // Korean / Global (and U.S.) keep running
    }

    // ------------------------------------------------------------------------------------------------------------------ before activation

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    public void Without_an_intact_activation_the_pipeline_is_exactly_what_the_us_owner_serves_and_no_japan_detector_runs(CountryChoiceState record)
    {
        var rig = MakeRig();
        rig.JpActivation.Value = record;
        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOn;   // a stored "On" without an activation does nothing

        Assert.Same(rig.Us.CurrentPipeline(), rig.Jp.CurrentPipeline());
        Assert.Empty(JpIds(rig.Jp.CurrentPipeline().Detect(Everything)));
        Assert.Equal(0, rig.Jp.BuildCount);
    }

    [Fact]
    public void Without_a_us_owner_the_base_pipeline_is_the_shipped_default_and_japan_text_is_unchanged_from_it()
    {
        var jp = JpGatedOptInOwner.Create(null, new Choice(), new Choice(), new Activation());
        var served = jp.CurrentPipeline();
        Assert.Equal(Describe(DetectionPipeline.CreateDefault().Detect(Everything)), Describe(served.Detect(Everything)));
        Assert.Empty(JpIds(served.Detect(Everything)));
    }

    // ------------------------------------------------------------------------------------------------------------------ after activation

    [Theory]
    [InlineData(CountrySettingObservation.AuthenticatedOn)]
    [InlineData(CountrySettingObservation.Missing)]
    [InlineData(CountrySettingObservation.Corrupt)]
    [InlineData(CountrySettingObservation.Unauthenticated)]
    [InlineData(CountrySettingObservation.UnknownVersion)]
    public void After_activation_every_observation_except_an_authenticated_off_runs_the_japan_pack(CountrySettingObservation observation)
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Value = observation;

        var ids = JpIds(rig.Jp.CurrentPipeline().Detect(Everything));
        Assert.Equal(["jp.address", "jp.bank_account", "jp.my_number", "jp.name", "jp.passport", "jp.phone"], ids);
    }

    [Fact]
    public void After_activation_an_authenticated_off_stops_only_japan()
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOff;

        var result = rig.Jp.CurrentPipeline().Detect(Everything);
        Assert.Empty(JpIds(result));
    }

    [Fact]
    public void An_unreadable_japan_choice_fails_the_scan_instead_of_guessing_off()
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Throw = true;
        Assert.Throws<InvalidOperationException>(() => rig.Jp.CurrentPipeline());
    }

    [Fact]
    public void An_undefined_observation_is_rejected_never_read_as_off()
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Value = (CountrySettingObservation)99;
        Assert.Throws<ArgumentOutOfRangeException>(() => rig.Jp.CurrentPipeline());
    }

    // ------------------------------------------------------------------------------------------------------------------ independence of the two packs

    private const string UsText = "SSN: 123-45-6789";

    [Fact]
    public void Japan_alone_does_not_turn_on_the_us_pack()
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;

        var result = rig.Jp.CurrentPipeline().Detect(UsText + "\n" + Everything);
        Assert.DoesNotContain(result.Candidates, c => c.PiiType == PiiType.UsSsn);
        Assert.NotEmpty(JpIds(result));
    }

    [Fact]
    public void Us_alone_is_exactly_the_us_owner_and_does_not_turn_on_japan()
    {
        var rig = MakeRig();
        rig.UsActivation.Value = CountryChoiceState.On;
        rig.UsChoice.Value = CountrySettingObservation.AuthenticatedOn;

        Assert.Same(rig.Us.CurrentPipeline(), rig.Jp.CurrentPipeline());
        var result = rig.Jp.CurrentPipeline().Detect(UsText + "\n" + Everything);
        Assert.Contains(result.Candidates, c => c.PiiType == PiiType.UsSsn);
        Assert.Empty(JpIds(result));
    }

    [Fact]
    public void Both_packs_on_run_both_and_each_off_switch_stops_only_its_own_pack()
    {
        var rig = MakeRig();
        rig.UsActivation.Value = CountryChoiceState.On;
        rig.UsChoice.Value = CountrySettingObservation.AuthenticatedOn;
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOn;

        string text = UsText + "\n" + Everything;
        var both = rig.Jp.CurrentPipeline().Detect(text);
        Assert.Contains(both.Candidates, c => c.PiiType == PiiType.UsSsn);
        Assert.Equal(6, JpIds(both).Count);

        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOff;
        var usOnly = rig.Jp.CurrentPipeline().Detect(text);
        Assert.Contains(usOnly.Candidates, c => c.PiiType == PiiType.UsSsn);
        Assert.Empty(JpIds(usOnly));

        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOn;
        rig.UsChoice.Value = CountrySettingObservation.AuthenticatedOff;
        var jpOnly = rig.Jp.CurrentPipeline().Detect(text);
        Assert.DoesNotContain(jpOnly.Candidates, c => c.PiiType == PiiType.UsSsn);
        Assert.Equal(6, JpIds(jpOnly).Count);
    }

    [Fact]
    public void A_change_of_either_setting_is_seen_by_the_next_scan_and_a_pipeline_is_rebuilt_only_when_the_key_changed()
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOn;

        var first = rig.Jp.CurrentPipeline();
        Assert.Same(first, rig.Jp.CurrentPipeline());
        Assert.Equal(1, rig.Jp.BuildCount);

        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOff;
        var off = rig.Jp.CurrentPipeline();
        Assert.NotSame(first, off);
        Assert.Equal(2, rig.Jp.BuildCount);

        rig.JpActivation.Value = CountryChoiceState.Missing;                 // deactivated: back to the base pipeline, nothing built
        Assert.Same(rig.Us.CurrentPipeline(), rig.Jp.CurrentPipeline());
        Assert.Equal(2, rig.Jp.BuildCount);
    }

    // ------------------------------------------------------------------------------------------------------------------ cross-pack collisions (reported, not hidden)

    private static DetectionResult DetectWithJapan(string text)
    {
        var rig = MakeRig();
        rig.JpActivation.Value = CountryChoiceState.On;
        rig.JpChoice.Value = CountrySettingObservation.AuthenticatedOn;
        return rig.Jp.CurrentPipeline().Detect(text);
    }

    [Fact]
    public void Collision_070_number_is_both_a_korean_voip_number_and_a_japanese_mobile_number_the_korean_detector_keeps_it()
    {
        // 070-XXXX-XXXX is valid in BOTH numbering plans. The same span is found by kr.phone (rank 300) and jp.phone (rank 315); the frozen resolver
        // keeps the lower rank, so Korean behaviour is unchanged. The text is protected as a phone number either way.
        var result = DetectWithJapan("070-1234-5678");
        var only = Assert.Single(result.Candidates);
        Assert.Equal("kr.phone", only.DetectorId.Value);
        Assert.Equal(PiiType.Phone, only.PiiType);
    }

    [Fact]
    public void Collision_labelled_my_number_is_a_my_number_even_with_korean_bank_context_next_to_it()
    {
        // The Korean bank detector reads a 10-14 digit run when a Korean account keyword is near (rank 40). jp.my_number (rank 35) outranks it for a
        // labelled, checksum-valid My Number, so the value is not mislabelled as a bank account. Without that keyword the Korean detector finds nothing.
        var alone = Assert.Single(DetectWithJapan("マイナンバー：123456789018").Candidates);
        Assert.Equal("jp.my_number", alone.DetectorId.Value);

        var withContext = DetectWithJapan("계좌 マイナンバー：123456789018");
        Assert.Contains(withContext.Candidates, c => c.DetectorId.Value == "jp.my_number");
        Assert.DoesNotContain(withContext.Candidates, c => c.PiiType == PiiType.BankAccountNumber);
    }

    [Fact]
    public void Collision_labelled_driver_licence_is_a_driver_licence_even_with_korean_bank_context_next_to_it()
    {
        var alone = Assert.Single(DetectWithJapan("運転免許証番号：123456789012").Candidates);
        Assert.Equal("jp.driver_license", alone.DetectorId.Value);

        var withContext = DetectWithJapan("계좌 運転免許証番号：123456789012");
        Assert.Contains(withContext.Candidates, c => c.DetectorId.Value == "jp.driver_license");
        Assert.DoesNotContain(withContext.Candidates, c => c.PiiType == PiiType.BankAccountNumber);
    }

    [Theory]
    [InlineData("123456789012")]
    [InlineData("1234 5678 9018")]
    [InlineData("1234567")]
    public void Unlabelled_digit_runs_are_exactly_as_the_shipped_pipeline_leaves_them_japan_adds_nothing(string bare)
    {
        Assert.Equal(Describe(DetectionPipeline.CreateDefault().Detect(bare)), Describe(DetectWithJapan(bare)));
        Assert.Empty(JpIds(DetectWithJapan(bare)));
    }

    [Theory]
    [InlineData("09012345678")]
    [InlineData("090-1234-5678")]
    [InlineData("03-1234-5678")]
    public void Japanese_phone_numbers_are_not_detected_by_the_shipped_pipeline_and_are_by_the_japan_pack(string phone)
    {
        // The shipped Korean phone detector knows only Korean prefixes: these numbers are not protected at all until the user turns Japan on.
        Assert.Empty(DetectionPipeline.CreateDefault().Detect(phone).Candidates);
        var found = Assert.Single(DetectWithJapan(phone).Candidates);
        Assert.Equal("jp.phone", found.DetectorId.Value);
        Assert.Equal(RiskLevel.Level2, found.RiskLevel);
    }

    [Fact]
    public void A_full_mixed_document_resolves_without_a_tie_or_an_overlap_and_japan_spans_never_overlap_each_other()
    {
        var result = DetectWithJapan(Everything + "\n070-1234-5678\n〒100-0001 東京都千代田区千代田1-1 サンプルビル302号室\n氏名：Taro Yamada");
        var ordered = result.Candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++)
        {
            Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
        }
    }

    // ------------------------------------------------------------------------------------------------------------------ the shipped default is untouched

    [Fact]
    public void The_shipped_default_pipeline_contains_no_japan_detector()
    {
        var result = DetectionPipeline.CreateDefault().Detect(Everything);
        Assert.Empty(JpIds(result));
        Assert.DoesNotContain(result.Candidates, c => c.PiiType is PiiType.JpMyNumber or PiiType.JpPassport or PiiType.JpDriverLicense or PiiType.JpResidenceCard);
    }

    [Fact]
    public void Disposal_makes_the_owner_refuse_to_serve()
    {
        var rig = MakeRig();
        rig.Jp.Dispose();
        Assert.Throws<ObjectDisposedException>(() => rig.Jp.CurrentPipeline());
        Assert.Throws<ObjectDisposedException>(() => rig.Jp.CurrentGate());
    }

    // ------------------------------------------------------------------------------------------------------------------ the registry/scope contracts

    [Fact]
    public void Japan_ids_are_owned_by_the_japan_pack_in_the_registry_and_the_scope_builds()
    {
        var scope = JpPackScope.Create(CountrySettingObservation.AuthenticatedOn);
        Assert.Equal(CountryPack.Japan, scope.Pack);
        Assert.Equal(8, scope.RequiredDetectorIds.Count);
    }

    [Fact]
    public void Alias_tokens_for_the_new_types_are_ascii_and_do_not_collide_with_any_existing_stem()
    {
        var types = Enum.GetValues<PiiType>();
        var stems = types.Select(t => AliasLabelProvider.GetLabel(t)).ToList();
        Assert.Equal(stems.Count, stems.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("MY-NUMBER", AliasLabelProvider.GetLabel(PiiType.JpMyNumber));
        foreach (var t in types)
        {
            Assert.Equal(AliasLabelProvider.GetLabel(t), AliasFamilyTable.FrozenTokenStem(AliasFamilyTable.FamilyOf(t)));
            Assert.True(PiiTypeIdCodec.TryFromStableId(PiiTypeIdCodec.ToStableId(t), out var back) && back == t);
        }
    }
}
