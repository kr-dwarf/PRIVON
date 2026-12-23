using System.Diagnostics;
using System.Text.RegularExpressions;
using Privon.BrProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.CaProductIntegration.Tests;

// PRIVON 0.4.5 (CA-WP01): the Canada opt-in gate/owner, the pipelines composed with the other five packs, and where packs read the same text. SYNTHETIC text only. The owner is built
// from fake choice/activation sources (no PrivonLocalStore, no DPAPI): the store-backed behaviour is covered by the App tests. Expected results come from docs/ca-pack.md.
public sealed class CaOwnerTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public CountrySettingObservation Read() => Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource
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

    private sealed record Rig(Pack Us, Pack Jp, Pack Uk, Pack Br, Pack In, Pack Ca, InGatedOptInOwner InOwner, CaGatedOptInOwner CaOwner);

    private static Rig MakeRig()
    {
        var us = new Pack();
        var jp = new Pack();
        var uk = new Pack();
        var br = new Pack();
        var india = new Pack();
        var canada = new Pack();
        var usOwner = UsGatedOptInOwner.Create(us.Choice, us.Activation, UsAuthoritySet.Production);
        var jpOwner = JpGatedOptInOwner.Create(usOwner, us.Choice, jp.Choice, jp.Activation);
        var ukOwner = UkGatedOptInOwner.Create(usOwner, jpOwner, us.Choice, jp.Choice, uk.Choice, uk.Activation);
        var brOwner = BrGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, br.Activation);
        var inOwner = InGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, india.Choice, india.Activation);
        var caOwner = CaGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, inOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, india.Choice, canada.Choice, canada.Activation);
        return new Rig(us, jp, uk, br, india, canada, inOwner, caOwner);
    }

    private const string Sin = "123 456 782";                 // Luhn-valid (nine digits)

    private const string CaText = "Full name: Marie Tremblay\nSIN: " + Sin + "\nTel: +1 416 555 0199\nPassport: AB123456\n123 Main St, Toronto ON M5V 2T6";

    private const string KrText = "연락처 010-1234-5678 주민번호 900101-1234567\n이메일 someone@example.com";

    private const string JpText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 03-1234-5678";

    private const string UkText = "National Insurance number: AB 12 34 56 C\nTel: 020 7946 0123";

    private const string BrText = "Nome completo: Maria da Silva\nCPF: 111.444.777-35\nCelular: (11) 91234-5678";

    private const string InText = "Aadhaar: 2341 2341 2346\nPAN: ABCPD1234E\nMobile: +91 98765 43210";

    private const string UsText = "SSN: 123-45-6789\nPhone: (212) 555-0199";

    private const string Others = KrText + "\n" + JpText + "\n" + UkText + "\n" + UsText + "\n" + BrText + "\n" + InText;

    private static bool IsCanada(DetectionCandidate c) => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal);

    private static List<string> Shape(IEnumerable<DetectionCandidate> candidates) =>
        candidates.OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}/{c.RiskLevel}").ToList();

    [Theory]
    [InlineData(CountryChoiceState.On, CaOptInGate.OptedIn)]
    [InlineData(CountryChoiceState.Missing, CaOptInGate.NotSelected)]
    [InlineData(CountryChoiceState.Corrupt, CaOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Unauthenticated, CaOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.UnknownVersion, CaOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Off, CaOptInGate.Unverifiable)]
    public void Only_an_intact_activation_opens_the_gate(CountryChoiceState record, CaOptInGate expected) =>
        Assert.Equal(expected, CaOptInGateRules.Resolve(record));

    [Fact]
    public void The_store_country_id_is_the_enum_name()
    {
        Assert.Equal("Canada", StoreBackedCaActivationSource.CountryId);
        Assert.Equal(StoreBackedCaActivationSource.CountryId, CountryPack.Canada.ToString());
        Assert.Equal(5, (int)CountryPack.Canada);
        foreach (var other in new[] { CountryPack.UnitedStates, CountryPack.Japan, CountryPack.UnitedKingdom, CountryPack.Brazil, CountryPack.India })
        {
            Assert.NotEqual("Canada", other.ToString());
        }
    }

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    [InlineData(CountryChoiceState.Off)]
    public void Without_an_intact_activation_the_pipeline_is_exactly_the_layer_below_and_no_canada_detector_runs(CountryChoiceState record)
    {
        var rig = MakeRig();
        rig.Ca.Activation.Value = record;
        rig.Ca.Choice.Value = CountrySettingObservation.AuthenticatedOn;     // a stray ON choice record does not open the gate

        Assert.Same(rig.InOwner.CurrentPipeline(), rig.CaOwner.CurrentPipeline());
        Assert.DoesNotContain(rig.CaOwner.CurrentPipeline().Detect(CaText).Candidates, IsCanada);
        Assert.Equal(0, rig.CaOwner.BuildCount);
    }

    [Fact]
    public void An_unreadable_activation_is_unverifiable_not_an_exception()
    {
        var rig = MakeRig();
        rig.Ca.Activation.Throw = true;
        Assert.Equal(CaOptInGate.Unverifiable, rig.CaOwner.CurrentGate());
        Assert.Same(rig.InOwner.CurrentPipeline(), rig.CaOwner.CurrentPipeline());
    }

    [Theory]
    [InlineData(CountrySettingObservation.Missing)]
    [InlineData(CountrySettingObservation.Corrupt)]
    [InlineData(CountrySettingObservation.Unauthenticated)]
    [InlineData(CountrySettingObservation.UnknownVersion)]
    [InlineData(CountrySettingObservation.AuthenticatedOn)]
    public void After_activation_only_an_authenticated_off_stops_the_pack(CountrySettingObservation observation)
    {
        var rig = MakeRig();
        rig.Ca.Activation.Value = CountryChoiceState.On;
        rig.Ca.Choice.Value = observation;

        Assert.Contains(rig.CaOwner.CurrentPipeline().Detect(CaText).Candidates, IsCanada);
        rig.Ca.Choice.Value = CountrySettingObservation.AuthenticatedOff;
        Assert.DoesNotContain(rig.CaOwner.CurrentPipeline().Detect(CaText).Candidates, IsCanada);
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void Canada_on_top_of_every_combination_changes_nothing_in_text_without_canadian_values(bool us, bool jp, bool uk, bool br, bool india)
    {
        var rig = MakeRig();
        if (us) rig.Us.TurnOn();
        if (jp) rig.Jp.TurnOn();
        if (uk) rig.Uk.TurnOn();
        if (br) rig.Br.TurnOn();
        if (india) rig.In.TurnOn();
        var below = Shape(rig.CaOwner.CurrentPipeline().Detect(Others).Candidates);
        Assert.Same(rig.InOwner.CurrentPipeline(), rig.CaOwner.CurrentPipeline());

        rig.Ca.TurnOn();
        var pipeline = rig.CaOwner.CurrentPipeline();

        Assert.Equal(below, Shape(pipeline.Detect(Others).Candidates));
        Assert.Same(pipeline, rig.CaOwner.CurrentPipeline());      // cached until a gate or an observation changes

        // Where another pack that is on reads the same label too (a name, a passport) the shared resolver keeps ONE candidate, so the count of Canada's own candidates depends on
        // the combination; what never depends on it is that each value is covered, once, whole.
        var all = pipeline.Detect(CaText).Candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < all.Count; i++) Assert.True(all[i - 1].Span.End <= all[i].Span.Start);
        foreach (string value in new[] { "Marie Tremblay", Sin, "+1 416 555 0199", "AB123456", "123 Main St, Toronto ON M5V 2T6" })
        {
            int at = CaText.IndexOf(value, StringComparison.Ordinal);
            for (int p = at; p < at + value.Length; p++) Assert.Contains(all, c => c.Span.Start <= p && p < c.Span.End);
        }

        Assert.Contains(all, d => IsCanada(d));
    }

    [Fact]
    public void With_no_other_pack_on_canada_reads_each_of_its_five_values_as_its_own_candidate()
    {
        var rig = MakeRig();
        rig.Ca.TurnOn();
        var found = rig.CaOwner.CurrentPipeline().Detect(CaText).Candidates.Where(IsCanada).Select(c => c.DetectorId!.Value).OrderBy(x => x).ToList();
        Assert.Equal(["ca.address", "ca.name", "ca.passport", "ca.phone", "ca.sin"], found);
    }

    public static TheoryData<bool, bool, bool, bool, bool> Combinations()
    {
        var data = new TheoryData<bool, bool, bool, bool, bool>();
        for (int mask = 0; mask < 32; mask++) data.Add((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0, (mask & 16) != 0);
        return data;
    }

    [Fact]
    public void Turning_canada_off_returns_the_lower_packs_results()
    {
        var rig = MakeRig();
        rig.Br.TurnOn();
        rig.In.TurnOn();
        rig.Ca.TurnOn();
        rig.Ca.Choice.Value = CountrySettingObservation.AuthenticatedOff;

        Assert.DoesNotContain(rig.CaOwner.CurrentPipeline().Detect(CaText + "\n" + BrText).Candidates, IsCanada);
        Assert.Equal(
            Shape(rig.InOwner.CurrentPipeline().Detect(Others).Candidates), Shape(rig.CaOwner.CurrentPipeline().Detect(Others).Candidates));
    }

    // ------------------------------------------------------------------------------------------------------------------ the same text read by two packs

    private static DetectionPipeline AllOn(bool canada = true)
    {
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        rig.In.TurnOn();
        if (canada) rig.Ca.TurnOn();
        return rig.CaOwner.CurrentPipeline();
    }

    private static DetectionPipeline CanadaOnly()
    {
        var rig = MakeRig();
        rig.Ca.TurnOn();
        return rig.CaOwner.CurrentPipeline();
    }

    // Texts that another family also reads. One candidate covers each, and the detector with the evidence for what the value is wins.
    [Theory]
    [InlineData("연락처 010-1234-5678", "010-1234-5678", "kr.phone")]
    [InlineData("Tel: 07700 900123", "07700 900123", "uk.phone")]
    [InlineData("Tel: (212) 555-0199", "(212) 555-0199", "us.phone")]
    [InlineData("Tel: 416-555-0199", "416-555-0199", "ca.phone")]
    [InlineData("Call +1 604 555 0199", "+1 604 555 0199", "ca.phone")]
    [InlineData("SIN: 123 456 782", "123 456 782", "ca.sin")]
    [InlineData("Postal code: M5V 2T6", "M5V 2T6", "ca.address")]
    [InlineData("contact marie@example.com", "marie@example.com", "global.email")]
    [InlineData("order 4111 1111 1111 1111 paid", "4111 1111 1111 1111", "global.card")]
    [InlineData("PAN: ABCPD1234E", "ABCPD1234E", "in.pan")]
    [InlineData("CPF: 111.444.777-35", "111.444.777-35", "br.cpf")]
    public void A_value_of_two_families_gets_exactly_one_candidate(string text, string value, string detectorId)
    {
        var one = Assert.Single(AllOn().Detect(text).Candidates);
        Assert.Equal(detectorId, one.DetectorId!.Value);
        Assert.Equal(value, text.Substring(one.Span.Start, one.Span.Length));
    }

    // Both packs read these (a label both know): the shared resolver keeps ONE candidate over the whole value.
    [Theory]
    [InlineData("Passport: 123456789", "123456789")]
    [InlineData("Account number: 123456789", "123456789")]
    [InlineData("Full name: Marie Tremblay", "Marie Tremblay")]
    [InlineData("Driver's licence: A1234-56789-01234", "A1234-56789-01234")]
    public void A_value_both_packs_read_is_covered_once_and_whole(string text, string value)
    {
        var all = AllOn().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < all.Count; i++) Assert.True(all[i - 1].Span.End <= all[i].Span.Start);
        int at = text.IndexOf(value, StringComparison.Ordinal);
        for (int p = at; p < at + value.Length; p++) Assert.Contains(all, c => c.Span.Start <= p && p < c.Span.End);
    }

    [Fact]
    public void With_canada_off_a_labelled_sin_and_a_canadian_phone_are_not_read_by_this_pack()
    {
        var pipeline = AllOn(canada: false);
        Assert.DoesNotContain(pipeline.Detect("SIN: 123 456 782\nTel: 416-555-0199\nPostal code: M5V 2T6").Candidates, IsCanada);
    }

    [Theory]
    [InlineData("SIN: 123 456 782")]
    [InlineData("send 123 456 782 now")]
    [InlineData("Passport: AB123456")]
    [InlineData("Health card: 1234-567-890-AB")]
    [InlineData("Driver's licence: A1234-56789-01234")]
    [InlineData("Account number: 00152-003-1234567")]
    [InlineData("+1 (416) 555-0199")]
    [InlineData("Téléphone : 514.555.0199 poste 22")]
    [InlineData("123 Main St, Toronto, ON M5V 2T6")]
    [InlineData("Apt 5 - 123 Rue Sainte-Catherine Ouest, Montréal (Québec) H3B 1A7")]
    [InlineData("Postal code: M5V 2T6")]
    [InlineData("Full name: Marie-Ève Tremblay")]
    [InlineData("Mme Gagnon")]
    public void With_every_pack_on_each_canadian_value_is_protected_exactly_once(string text)
    {
        var candidates = AllOn().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();

        Assert.NotEmpty(candidates);
        for (int i = 1; i < candidates.Count; i++) Assert.True(candidates[i - 1].Span.End <= candidates[i].Span.Start);

        // Every digit of the value is inside a candidate: nothing is left half replaced.
        for (int at = 0; at < text.Length; at++)
        {
            if (char.IsAsciiDigit(text[at])) Assert.Contains(candidates, c => c.Span.Start <= at && at < c.Span.End);
        }
    }

    // ------------------------------------------------------------------------------------------------------ e-mail overlap against the REAL Global detector
    // The question is never "does this look like an address" but "did global.email report a candidate that covers the value". See docs/ca-pack.md (E-mail addresses).

    private static (List<DetectionCandidate> All, bool Any) Candidates(string text, bool canadaOn)
    {
        var all = AllOn(canadaOn).Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();
        return (all, all.Any(c => c.DetectorId!.Value == "global.email"));
    }

    private static List<(int Start, int End)> GlobalAddresses(string text) =>
        DetectionPipeline.CreateDefault().Detect(text).Candidates.Where(c => c.PiiType == PiiType.Email).Select(c => (c.Span.Start, c.Span.End)).ToList();

    [Theory]
    [InlineData("mail marie.tremblay@example.com plain")]
    [InlineData("SIN: 123 456 782; mail marie123456782@example.com")]
    [InlineData("Passport: AB123456; mail marie.AB123456@example.com")]
    [InlineData("Tel: 416-555-0199; mail 4165550199@example.com")]
    [InlineData("mail 123-main-st@example.com M5V 2T6")]
    public void An_email_address_next_to_a_canadian_value_is_covered_whole_with_canada_on_and_off(string text)
    {
        foreach (bool canadaOn in new[] { false, true })
        {
            var (all, _) = Candidates(text, canadaOn);
            foreach (var (start, end) in GlobalAddresses(text))
            {
                for (int at = start; at < end; at++)
                {
                    Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"canada {(canadaOn ? "on" : "off")}: position {at} of the address is left in clear");
                }
            }
        }
    }

    // A LEVEL 3 value that overlaps an address the Global detector reports keeps Level 3 and covers the WHOLE address (the same approved policy as the India and Brazil packs).
    [Theory]
    [InlineData("Passport: AB123456@example.com", "ca.passport", "AB123456@example.com")]
    [InlineData("Passport: AB123456 (at) example.com", "ca.passport", "AB123456 (at) example.com")]
    [InlineData("Account number: 1234567@bank.test", "ca.bank_account", "1234567@bank.test")]
    [InlineData("SIN: 123 456 782@example.com", "ca.sin", "123 456 782@example.com")]      // the address starts inside the value
    [InlineData("OHIP: 1234567890@example.com", "ca.health_card", "1234567890@example.com")]
    [InlineData("DL: 123456@example.com", "ca.driver_licence", "123456@example.com")]
    [InlineData("Health card: ABCD12345678@example.com", "ca.health_card", "ABCD12345678@example.com")]
    public void A_level_3_value_in_or_at_an_address_is_one_level_3_candidate_over_the_whole_address(string text, string detector, string covered)
    {
        Assert.NotEmpty(GlobalAddresses(text));      // the Global detector must accept this form for the case to mean anything
        var all = CanadaOnly().Detect(text).Candidates;
        var one = Assert.Single(all);
        Assert.Equal(detector, one.DetectorId!.Value);
        Assert.Equal(RiskLevel.Level3, one.RiskLevel);
        Assert.Equal(covered, text.Substring(one.Span.Start, one.Span.Length));
    }

    // A Level 2 value that only PARTLY overlaps an address is protected whole and the part of the address outside it is an e-mail value of its own (the partial-overlap rule).
    [Theory]
    [InlineData("Tel: +1 416 555 0199@example.com")]
    [InlineData("Tel: (416) 555-0199@example.com")]
    [InlineData("Full name: Marie Tremblay.mt@example.com")]
    public void A_level_2_value_that_partly_overlaps_an_address_is_protected_whole_and_no_part_of_the_address_is_left(string text)
    {
        var all = CanadaOnly().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();
        foreach (var (start, end) in GlobalAddresses(text))
        {
            for (int at = start; at < end; at++) Assert.Contains(all, c => c.Span.Start <= at && at < c.Span.End);
        }

        var ca = all.Where(IsCanada).ToList();
        Assert.NotEmpty(ca);
        Assert.All(ca, c => Assert.Equal(RiskLevel.Level2, c.RiskLevel));
        for (int i = 1; i < all.Count; i++) Assert.True(all[i - 1].Span.End <= all[i].Span.Start);
    }

    [Fact]
    public void An_address_line_holding_an_email_is_not_split_and_the_postal_code_is_still_covered()
    {
        string text = "123 Main St, Toronto ON M5V 2T6 mail marie@example.com";
        var (all, _) = Candidates(text, canadaOn: true);
        Assert.Contains(all, c => c.DetectorId!.Value == "ca.address" && text.Substring(c.Span.Start, c.Span.Length) == "123 Main St, Toronto ON M5V 2T6");
        Assert.Contains(all, c => c.DetectorId!.Value == "global.email");
    }

    [Fact]
    public void Two_level_3_values_of_one_detector_in_one_address_do_not_fail_the_scan()
    {
        string text = "Account number: 1234567 and account: 7654321@bank.test";
        var (all, _) = Candidates(text, canadaOn: true);
        Assert.NotEmpty(all);
        foreach (var (start, end) in GlobalAddresses(text))
        {
            for (int at = start; at < end; at++) Assert.Contains(all, c => c.Span.Start <= at && at < c.Span.End);
        }
    }

    // ------------------------------------------------------------------------------------------------------------------------------ bounded time

    [Theory]
    [InlineData(5_000, true)]
    [InlineData(5_000, false)]
    public void Many_canadian_values_and_many_addresses_are_scanned_in_bounded_time(int repeats, bool withAddresses)
    {
        string unit = withAddresses ? "SIN: 123 456 782 mail marie.AB123456@example.com plain.user@example.com; " : "SIN: 123 456 782 Tel: 416-555-0199; ";
        string text = string.Concat(Enumerable.Repeat(unit, repeats));
        var pipeline = AllOn();

        var watch = Stopwatch.StartNew();
        var candidates = pipeline.Detect(text).Candidates;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{repeats} {withAddresses}: {watch.Elapsed}");
        Assert.Equal(repeats, candidates.Count(c => c.DetectorId!.Value == "ca.sin"));
        Assert.Equal(withAddresses ? 2 * repeats : 0, candidates.Count(c => c.DetectorId!.Value == "global.email"));      // the plain address and the one beside the labelled-free token
        if (!withAddresses) Assert.Equal(repeats, candidates.Count(c => c.DetectorId!.Value == "ca.phone"));
    }

    [Theory]
    [InlineData("123 Main St, ")]
    [InlineData("SIN: 123 456 782 mail a.123@example.com ")]
    [InlineData("Tel: 416-555-0199@a.ca ")]
    [InlineData("Account: 1234567@a.ca ")]
    [InlineData("1 ")]
    public void Dense_and_glued_inputs_of_400000_characters_are_scanned_in_bounded_time_with_every_pack_on(string unit)
    {
        string text = string.Concat(Enumerable.Repeat(unit, 400_000 / unit.Length + 1))[..400_000];
        var pipeline = AllOn();
        var watch = Stopwatch.StartNew();
        _ = pipeline.Detect(text);
        watch.Stop();
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"'{unit}' took {watch.Elapsed}");
    }

    // Differential against the Global detector on random token soup (fixed seed): with Canada on, (1) every position of every address the Global detector reports is still inside a
    // candidate, (2) a Level 3 Canada candidate that overlaps such an address covers all of it.
    [Fact]
    public void On_random_soup_canada_never_leaves_part_of_an_address_in_clear_and_a_level_3_value_covers_all_of_an_address_it_overlaps()
    {
        string[] tokens =
        [
            "SIN: ", "123 456 782", "123456782", "Passport: ", "AB123456", "Account number: ", "1234567", "OHIP ", "1234567890", "DL: ", "@", ".", "example.com", "example", "(at)", "[at]",
            "(dot)", " (dot) ", "-", "_", "marie", "x.y", "com", " ", " ", "\n", "mail ", new string('q', 90), "416-555-0199", "Tel: ", "+1 604 555 0199", "123 Main St, ", "M5V 2T6", "Full name: ",
            "Marie Tremblay", "Nom : ", "ext. 12",
        ];
        var random = new Random(20261218);
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        rig.In.TurnOn();
        rig.Ca.TurnOn();
        var on = rig.CaOwner.CurrentPipeline();
        for (int n = 0; n < 4000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(2, 14)).Select(_ => tokens[random.Next(tokens.Length)]));
            var all = on.Detect(text).Candidates;
            var allEmailSpans = DetectionPipeline.CreateDefault().Detect(text).Candidates.Where(c => c.PiiType == PiiType.Email).ToList();

            foreach (var email in allEmailSpans)
            {
                for (int at = email.Span.Start; at < email.Span.End; at++)
                {
                    Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"left in clear at {at}: {text.Replace("\n", "\\n")}");
                }
            }

            foreach (var ca in all.Where(c => IsCanada(c) && c.RiskLevel == RiskLevel.Level3))
            {
                foreach (var e in allEmailSpans.Where(e => e.Span.Start < ca.Span.End && ca.Span.Start < e.Span.End))
                {
                    Assert.True(ca.Span.Start <= e.Span.Start && e.Span.End <= ca.Span.End, $"a Level 3 value does not cover the whole address: {text.Replace("\n", "\\n")}");
                }
            }

            var ordered = all.OrderBy(c => c.Span.Start).ToList();
            for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start, $"overlap: {text.Replace("\n", "\\n")}");
        }
    }
}
