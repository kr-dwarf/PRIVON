using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.BrProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.BrProductIntegration.Tests;

// PRIVON 0.4.3 (BR-WP01): the Brazil opt-in gate/owner, the pipelines composed with the other packs, and where packs read the same text. SYNTHETIC text only. The owner
// is built from fake choice/activation sources (no PrivonLocalStore, no DPAPI): the store-backed behaviour is covered by the App tests.
public sealed class BrOwnerTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public CountrySettingObservation Read() => Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource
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

    private sealed record Rig(Pack Us, Pack Jp, Pack Uk, Pack Br, UkGatedOptInOwner UkOwner, BrGatedOptInOwner BrOwner);

    private static Rig MakeRig()
    {
        var us = new Pack();
        var jp = new Pack();
        var uk = new Pack();
        var br = new Pack();
        var usOwner = UsGatedOptInOwner.Create(us.Choice, us.Activation, UsAuthoritySet.Production);
        var jpOwner = JpGatedOptInOwner.Create(usOwner, us.Choice, jp.Choice, jp.Activation);
        var ukOwner = UkGatedOptInOwner.Create(usOwner, jpOwner, us.Choice, jp.Choice, uk.Choice, uk.Activation);
        var brOwner = BrGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, br.Activation);
        return new Rig(us, jp, uk, br, ukOwner, brOwner);
    }

    private const string BrText =
        "Nome completo: Maria da Silva\nCPF: 111.444.777-35\nCNPJ: 12.ABC.345/01DE-35\nCelular: (11) 91234-5678\nRua das Flores, 123\nPassaporte CS265436";

    private const string KrText = "연락처 010-1234-5678 주민번호 900101-1234567\n이메일 someone@example.com";

    private const string JpText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 03-1234-5678";

    private const string UkText = "National Insurance number: AB 12 34 56 C\nTel: 020 7946 0123";

    private const string UsText = "SSN: 123-45-6789";

    private const string Others = KrText + "\n" + JpText + "\n" + UkText + "\n" + UsText;

    private static bool IsBrazil(DetectionCandidate c) => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("br.", StringComparison.Ordinal);

    private static List<string> Shape(IEnumerable<DetectionCandidate> candidates) =>
        candidates.OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}/{c.RiskLevel}").ToList();

    [Theory]
    [InlineData(CountryChoiceState.On, BrOptInGate.OptedIn)]
    [InlineData(CountryChoiceState.Missing, BrOptInGate.NotSelected)]
    [InlineData(CountryChoiceState.Corrupt, BrOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Unauthenticated, BrOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.UnknownVersion, BrOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Off, BrOptInGate.Unverifiable)]
    public void Only_an_intact_activation_opens_the_gate(CountryChoiceState record, BrOptInGate expected) =>
        Assert.Equal(expected, BrOptInGateRules.Resolve(record));

    [Fact]
    public void The_store_country_id_is_the_enum_name()
    {
        Assert.Equal("Brazil", StoreBackedBrActivationSource.CountryId);
        Assert.Equal(StoreBackedBrActivationSource.CountryId, CountryPack.Brazil.ToString());
    }

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    [InlineData(CountryChoiceState.Off)]
    public void Without_an_intact_activation_the_pipeline_is_exactly_the_layer_below_and_no_brazil_detector_runs(CountryChoiceState record)
    {
        var rig = MakeRig();
        rig.Br.Activation.Value = record;
        rig.Br.Choice.Value = CountrySettingObservation.AuthenticatedOn;     // a stray ON choice record does not open the gate

        Assert.Same(rig.UkOwner.CurrentPipeline(), rig.BrOwner.CurrentPipeline());
        Assert.DoesNotContain(rig.BrOwner.CurrentPipeline().Detect(BrText).Candidates, IsBrazil);
        Assert.Equal(0, rig.BrOwner.BuildCount);
    }

    [Fact]
    public void An_unreadable_activation_is_unverifiable_not_an_exception()
    {
        var rig = MakeRig();
        rig.Br.Activation.Throw = true;
        Assert.Equal(BrOptInGate.Unverifiable, rig.BrOwner.CurrentGate());
        Assert.Same(rig.UkOwner.CurrentPipeline(), rig.BrOwner.CurrentPipeline());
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
        rig.Br.Activation.Value = CountryChoiceState.On;
        rig.Br.Choice.Value = observation;

        Assert.Contains(rig.BrOwner.CurrentPipeline().Detect(BrText).Candidates, IsBrazil);
        rig.Br.Choice.Value = CountrySettingObservation.AuthenticatedOff;
        Assert.DoesNotContain(rig.BrOwner.CurrentPipeline().Detect(BrText).Candidates, IsBrazil);
    }

    // Every combination of the three lower packs: Brazil adds its own candidates and changes nothing about text that holds no Brazilian value.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void Brazil_on_top_of_every_combination_changes_nothing_in_text_without_brazilian_values(bool us, bool jp, bool uk)
    {
        var rig = MakeRig();
        if (us) rig.Us.TurnOn();
        if (jp) rig.Jp.TurnOn();
        if (uk) rig.Uk.TurnOn();
        var below = Shape(rig.BrOwner.CurrentPipeline().Detect(Others).Candidates);

        rig.Br.TurnOn();
        var pipeline = rig.BrOwner.CurrentPipeline();

        Assert.Equal(below, Shape(pipeline.Detect(Others).Candidates));
        Assert.Equal(6, pipeline.Detect(BrText).Candidates.Count(IsBrazil));
        Assert.Same(pipeline, rig.BrOwner.CurrentPipeline());      // cached until a gate or an observation changes
    }

    [Fact]
    public void Turning_brazil_off_returns_the_lower_packs_results()
    {
        var rig = MakeRig();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        rig.Br.Choice.Value = CountrySettingObservation.AuthenticatedOff;

        Assert.DoesNotContain(rig.BrOwner.CurrentPipeline().Detect(BrText + "\n" + UkText).Candidates, IsBrazil);
        Assert.Equal(
            Shape(rig.UkOwner.CurrentPipeline().Detect(Others).Candidates), Shape(rig.BrOwner.CurrentPipeline().Detect(Others).Candidates));
    }

    // ------------------------------------------------------------------------------------------------------------------ the same text read by two packs

    private static DetectionPipeline AllOn()
    {
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        return rig.BrOwner.CurrentPipeline();
    }

    // Synthetic numbers that pass the CPF check digits AND have the shape of another family. One candidate covers each, and a detector that has more evidence for what
    // the number is (a phone shape, a label) wins over the bare CPF question.
    [Theory]
    [InlineData("01012340074", "01012340074", "kr.phone", RiskLevel.Level2)]          // a Korean mobile number
    [InlineData("07700900019", "07700900019", "uk.phone", RiskLevel.Level2)]          // a UK mobile number
    [InlineData("Tel: 02079400029", "02079400029", "uk.phone", RiskLevel.Level2)]     // a UK landline behind a phone label
    [InlineData("Tel: 11987600010", "11987600010", "br.phone", RiskLevel.Level2)]     // a Brazilian mobile behind a phone label
    [InlineData("(11) 98760-0010", "(11) 98760-0010", "br.phone", RiskLevel.Level2)]
    [InlineData("11987600010", "11987600010", "br.cpf", RiskLevel.Level1)]            // the same digits with no evidence of a phone: a question
    [InlineData("PIS: 29000000092", "29000000092", "br.pis", RiskLevel.Level3)]       // valid as PIS and as CPF
    [InlineData("29000000092", "29000000092", "br.cpf", RiskLevel.Level1)]
    [InlineData("Pix: 11987600010", "11987600010", "br.cpf", RiskLevel.Level3)]
    [InlineData("11144477735", "11144477735", "br.cpf", RiskLevel.Level1)]
    public void A_number_of_two_families_gets_exactly_one_candidate(string text, string value, string detectorId, RiskLevel level)
    {
        var one = Assert.Single(AllOn().Detect(text).Candidates);
        Assert.Equal(detectorId, one.DetectorId!.Value);
        Assert.Equal(level, one.RiskLevel);
        Assert.Equal(value, text.Substring(one.Span.Start, one.Span.Length));
    }

    // The approved policy (Controller, after in2): a Level 3 value that overlaps an address the Global detector reports keeps Level 3 and covers the WHOLE address. Before, an
    // identified CPF repeated inside an address was lowered to Level 2 by a local 80-character look at the text (which also disagreed with the Global detector), so that an
    // e-mail category setting, a trusted target or an exception could leave the digits in clear; and a labelled or punctuated CPF at the edge of an address left the rest of the
    // address in clear.
    [Theory]
    [InlineData("CPF 529.982.247-25 email joao.52998224725@mail.test", "br.cpf", "joao.52998224725@mail.test")]
    [InlineData("CPF 529.982.247-25 email 52998224725@mail.test", "br.cpf", "52998224725@mail.test")]
    [InlineData("CPF: 529.982.247-25@mail.test", "br.cpf", "529.982.247-25@mail.test")]
    [InlineData("joao.529.982.247-25@mail.test", "br.cpf", "joao.529.982.247-25@mail.test")]
    [InlineData("Pix: 52998224725@mail.test", "br.cpf", "52998224725@mail.test")]
    [InlineData("CPF 529.982.247-25 joao.52998224725@mail(dot)test", "br.cpf", "joao.52998224725@mail(dot)test")]
    [InlineData("CPF 529.982.247-25 joao.52998224725 (at) mail.test", "br.cpf", "joao.52998224725 (at) mail.test")]
    public void A_level_3_value_in_or_at_an_address_covers_the_whole_address_at_level_3(string text, string detector, string covered)
    {
        var candidates = AllOn().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();
        var last = candidates[^1];
        Assert.Equal(detector, last.DetectorId!.Value);
        Assert.Equal(RiskLevel.Level3, last.RiskLevel);
        Assert.Equal(covered, text.Substring(last.Span.Start, last.Span.Length));
        Assert.DoesNotContain(candidates, c => c.DetectorId!.Value == "global.email");
        for (int i = 1; i < candidates.Count; i++) Assert.True(candidates[i - 1].Span.End <= candidates[i].Span.Start);
    }

    // The Global detector decides what an address is. Where it reports none, the repeat keeps Level 3 as a value of its own (Before: a local 80-character look lowered it).
    [Theory]
    [InlineData("CPF 529.982.247-25 joao.52998224725@mail.test-")]
    [InlineData("CPF 529.982.247-25 joao.52998224725@mail.test1")]
    [InlineData("CPF 529.982.247-25 joao.52998224725@mail")]
    public void Where_the_global_detector_reports_no_address_a_repeat_keeps_level_3(string text)
    {
        var candidates = AllOn().Detect(text).Candidates;
        Assert.DoesNotContain(candidates, c => c.DetectorId!.Value == "global.email");
        Assert.All(candidates.Where(c => c.DetectorId!.Value == "br.cpf"), c => Assert.Equal(RiskLevel.Level3, c.RiskLevel));
        Assert.Equal(2, candidates.Count(c => c.DetectorId!.Value == "br.cpf"));
    }

    // An address without a Brazilian value stays the Global candidate; a bare CPF is not read inside an address at all.
    [Theory]
    [InlineData("email joao.silva@mail.test")]
    [InlineData("email joao.52998224725@mail.test")]
    public void An_address_without_an_identified_cpf_is_the_global_candidate(string text)
    {
        var one = Assert.Single(AllOn().Detect(text).Candidates);
        Assert.Equal("global.email", one.DetectorId!.Value);
    }

    // Two Level 3 values of one detector in one address are widened to the same span: one candidate covers the address and the scan does not fail.
    [Theory]
    [InlineData("CPF: 111.444.777-35 CPF: 529.982.247-25 mail 11144477735.52998224725@x.in")]
    [InlineData("CPF: 111.444.777-35 mail 11144477735.52998224725@x.in")]
    public void Two_level_3_values_of_one_detector_in_one_address_do_not_fail_the_scan(string text)
    {
        var candidates = AllOn().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();
        int at = text.IndexOf("11144477735.", StringComparison.Ordinal);
        for (int i = at; i < text.Length; i++) Assert.True(candidates.Any(c => c.Span.Start <= i && i < c.Span.End), $"position {i} is left in clear");
        for (int i = 1; i < candidates.Count; i++) Assert.True(candidates[i - 1].Span.End <= candidates[i].Span.Start);
    }

    // A Level 2 value that only PARTLY overlaps an address is kept whole (the e-mail setting must not cut its protected range) and the part of the address outside it is an e-mail
    // value of its own; where the address is longer than the value (the shared resolver would keep the address), the value is widened over the address.
    [Theory]
    [InlineData("CNPJ: 11.222.333/0001-81@mail.test", "br.cnpj", "11.222.333/0001-81", "@mail.test")]
    [InlineData("Rua das Flores, 123@mail.test", "br.address", "Rua das Flores, 123", "@mail.test")]
    public void A_level_2_value_that_partly_overlaps_an_address_is_whole_and_the_rest_of_the_address_is_an_email_value(string text, string detector, string value, string rest)
    {
        var candidates = AllOn().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();
        Assert.Equal(2, candidates.Count);
        Assert.Equal(detector, candidates[0].DetectorId!.Value);
        Assert.Equal(value, text.Substring(candidates[0].Span.Start, candidates[0].Span.Length));
        Assert.Equal(PiiType.Email, candidates[1].PiiType);
        Assert.Equal(rest, text.Substring(candidates[1].Span.Start, candidates[1].Span.Length));
    }

    [Theory]
    [InlineData("Nome completo: Maria da Silva@mail.test", "br.name", "Maria da Silva@mail.test")]
    [InlineData("CNPJ: 11.222.333/0001-81.mail@mail.test", "br.cnpj", "11.222.333/0001-81.mail@mail.test")]
    public void A_level_2_value_that_the_longer_address_would_win_is_widened_over_the_address(string text, string detector, string covered)
    {
        var one = Assert.Single(AllOn().Detect(text).Candidates);
        Assert.Equal(detector, one.DetectorId!.Value);
        Assert.Equal(covered, text.Substring(one.Span.Start, one.Span.Length));
    }

    // Review (Opus): the widened (or whole) value can still lose to ANOTHER pack candidate of the same overlap group (here a Brazilian address line that follows the e-mail address); the
    // part of the value outside the address is then kept as a fallback, so that with e-mail on nothing of the value is left in clear.
    [Theory]
    [InlineData("11.222.333/0001-81@gmail.com.Rua das Flores, 123, Sao Paulo - SP, 01234-567", "11.222.333/0001-81")]
    [InlineData("Telefone: +55 11 91234-5678@gmail.com.Rua das Flores, 123, Sao Paulo - SP, 01234-567", "+55 11 91234-5678")]
    public void A_value_that_loses_to_another_candidate_of_its_group_keeps_its_outside_part(string text, string value)
    {
        var candidates = AllOn().Detect(text).Candidates;
        int start = text.IndexOf(value, StringComparison.Ordinal);
        for (int at = start; at < start + value.Length; at++)
        {
            if (char.IsWhiteSpace(text[at])) continue;
            Assert.True(candidates.Any(c => c.Span.Start <= at && at < c.Span.End), $"position {at} ({text[at]}) of '{value}' is left in clear in: {text}");
        }

        var ordered = candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
    }

    // Review (fuzz): two candidates of ONE detector at the same level that overlap each other would tie on every key and the shared resolver would refuse the whole scan. The pieces a
    // detector emits for a value and the address that overlaps it never overlap one another.
    [Theory]
    [InlineData("start +55 11 91234-5678(dot)Rua das Flores, 123@gmail.com.Rua das Flores, 123, Sao Paulo - SP, 01234-567Mobile: ")]
    [InlineData("Rua das Flores, 123@gmail.com.Rua das Flores, 123, Sao Paulo - SP, 01234-567")]
    [InlineData("CNPJ: 11.222.333/0001-81@mail.test CNPJ: 11.222.333/0001-81@mail.test")]
    public void The_pieces_one_detector_emits_next_to_an_address_never_tie_with_one_another(string text)
    {
        var candidates = AllOn().Detect(text).Candidates.OrderBy(c => c.Span.Start).ToList();       // the scan does not throw
        for (int i = 1; i < candidates.Count; i++) Assert.True(candidates[i - 1].Span.End <= candidates[i].Span.Start);
        foreach (var email in DetectionPipeline.CreateDefault().Detect(text).Candidates.Where(c => c.PiiType == PiiType.Email))
        {
            for (int at = email.Span.Start; at < email.Span.End; at++) Assert.True(candidates.Any(c => c.Span.Start <= at && at < c.Span.End), $"address character {at} left in clear");
        }
    }

    // Dense input of partly overlapping values and addresses (G1-4 family): the cover spans are looked up by index, not compared pairwise, so the scan stays near-linear.
    [Theory]
    [InlineData("CNPJ: 11.222.333/0001-81@mail.test ")]
    [InlineData("Rua das Flores, 123@mail.test ")]
    public void Many_values_that_partly_overlap_addresses_are_scanned_in_bounded_time(string unit)
    {
        string text = string.Concat(Enumerable.Repeat(unit, 200_000 / unit.Length));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var candidates = AllOn().Detect(text).Candidates;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed.ToString());
        Assert.Equal(2 * (200_000 / unit.Length), candidates.Count);            // the whole value and the rest of the address, for each unit
    }

    // Review (Opus): an address that reaches from one address line into the NEXT (`123@a.in.Rua`) overlaps two values of one detector; keeping both whole chained the whole text into
    // ONE overlap group, and the shared resolver is quadratic inside a group (21 s at 400,000 characters). Such an address follows the previous handling (each value keeps its part
    // outside the address), which does not chain.
    [Fact]
    public void Glued_address_lines_that_chain_through_addresses_are_scanned_in_bounded_time()
    {
        string text = string.Concat(Enumerable.Repeat("Rua das Flores, 123@a.in.", 400_000 / 25));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var candidates = AllOn().Detect(text).Candidates;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed.ToString());
        var ordered = candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
    }

    // A value below Level 3 that only overlaps an address the real Global detector reports (the address starts inside it, or it contains an address) must leave neither the part
    // of the value outside the address nor the rest of the address in clear: the shared resolver never lets two candidates overlap, so the value keeps only the part outside the address.
    // (Before, the longer value won and "@mail.test" stayed in the text; or the address won and the front of the value stayed.)
    [Theory]
    [InlineData("CNPJ: 11.222.333/0001-81@mail.test", "11.222.333/0001-81", "@mail.test")]
    [InlineData("ana.CNPJ 11.222.333/0001-81@mail.test", "11.222.333/0001-81", "@mail.test")]
    [InlineData("Rua das Flores, 123@mail.test", "Rua das Flores, 123", "@mail.test")]
    [InlineData("Nome completo: Maria da Silva@mail.test", "Maria da Silva", "@mail.test")]
    [InlineData("Celular: (11) 91234-5678@mail.test", "91234-5678", "@mail.test")]
    public void A_value_below_level_3_that_overlaps_an_address_leaves_neither_part_in_clear(string text, string value, string rest)
    {
        var candidates = AllOn().Detect(text).Candidates;
        foreach (string part in new[] { value, rest })
        {
            int start = text.IndexOf(part, StringComparison.Ordinal);
            for (int at = start; at < start + part.Length; at++)
            {
                if (char.IsWhiteSpace(text[at])) continue;       // the blank between the part of the value and the address stays in the text
                Assert.True(candidates.Any(c => c.Span.Start <= at && at < c.Span.End), $"position {at} ({text[at]}) of '{part}' is left in clear in: {text}");
            }
        }

        var ordered = candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
    }

    [Fact]
    public void With_brazil_off_an_eleven_digit_cpf_is_not_read_at_all()
    {
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        Assert.Empty(rig.BrOwner.CurrentPipeline().Detect("pedido 11144477735").Candidates);
    }

    [Theory]
    [InlineData("+55 11 91234-5678")]
    [InlineData("(11) 91234-5678")]
    [InlineData("(011) 3456-7890")]
    [InlineData("11 91234-5678")]
    [InlineData("CPF: 111.444.777-35")]
    [InlineData("CPF 11144477735")]
    [InlineData("CNPJ 12.ABC.345/01DE-35")]
    [InlineData("Passport number: CS265436")]
    [InlineData("Conta corrente: 12345678-9")]
    [InlineData("Chave Pix: 123e4567-e89b-12d3-a456-426655440000")]
    [InlineData("Nome completo: Maria da Silva")]
    [InlineData("Dr. Carlos Lima")]
    [InlineData("00020126580014br.gov.bcb.pix0136someone@example.com5204000053039865802BR6008BRASILIA63041D3D")]
    public void With_every_pack_on_each_brazilian_value_is_protected_exactly_once(string text)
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
}
