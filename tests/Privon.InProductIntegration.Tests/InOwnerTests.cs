using System.Diagnostics;
using Privon.BrProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.InProductIntegration.Tests;

// PRIVON 0.4.4 (IN-WP01): the India opt-in gate/owner, the pipelines composed with the other four packs, and where packs read the same text. SYNTHETIC text only. The owner
// is built from fake choice/activation sources (no PrivonLocalStore, no DPAPI): the store-backed behaviour is covered by the App tests.
public sealed class InOwnerTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public CountrySettingObservation Read() => Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource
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

    private sealed record Rig(Pack Us, Pack Jp, Pack Uk, Pack Br, Pack In, BrGatedOptInOwner BrOwner, InGatedOptInOwner InOwner);

    private static Rig MakeRig()
    {
        var us = new Pack();
        var jp = new Pack();
        var uk = new Pack();
        var br = new Pack();
        var india = new Pack();
        var usOwner = UsGatedOptInOwner.Create(us.Choice, us.Activation, UsAuthoritySet.Production);
        var jpOwner = JpGatedOptInOwner.Create(usOwner, us.Choice, jp.Choice, jp.Activation);
        var ukOwner = UkGatedOptInOwner.Create(usOwner, jpOwner, us.Choice, jp.Choice, uk.Choice, uk.Activation);
        var brOwner = BrGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, br.Activation);
        var inOwner = InGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, us.Choice, jp.Choice, uk.Choice, br.Choice, india.Choice, india.Activation);
        return new Rig(us, jp, uk, br, india, brOwner, inOwner);
    }

    private const string InText =
        "Rahul Sharma S/o Ramesh Kumar\nAadhaar: 2341 2341 2346\nPAN: ABCPD1234E\nMobile: +91 98765 43210\nUPI ID: rahul@okaxis";

    private const string KrText = "연락처 010-1234-5678 주민번호 900101-1234567\n이메일 someone@example.com";

    private const string JpText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 03-1234-5678";

    private const string UkText = "National Insurance number: AB 12 34 56 C\nTel: 020 7946 0123";

    private const string BrText = "Nome completo: Maria da Silva\nCPF: 111.444.777-35\nCelular: (11) 91234-5678";

    private const string UsText = "SSN: 123-45-6789";

    private const string Others = KrText + "\n" + JpText + "\n" + UkText + "\n" + UsText + "\n" + BrText;

    private static bool IsIndia(DetectionCandidate c) => c.DetectorId.HasValue && c.DetectorId.Value.StartsWith("in.", StringComparison.Ordinal);

    private static List<string> Shape(IEnumerable<DetectionCandidate> candidates) =>
        candidates.OrderBy(c => c.Span.Start).Select(c => $"{c.PiiType}@{c.Span.Start}+{c.Span.Length}/{c.RiskLevel}").ToList();

    [Theory]
    [InlineData(CountryChoiceState.On, InOptInGate.OptedIn)]
    [InlineData(CountryChoiceState.Missing, InOptInGate.NotSelected)]
    [InlineData(CountryChoiceState.Corrupt, InOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Unauthenticated, InOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.UnknownVersion, InOptInGate.Unverifiable)]
    [InlineData(CountryChoiceState.Off, InOptInGate.Unverifiable)]
    public void Only_an_intact_activation_opens_the_gate(CountryChoiceState record, InOptInGate expected) =>
        Assert.Equal(expected, InOptInGateRules.Resolve(record));

    [Fact]
    public void The_store_country_id_is_the_enum_name()
    {
        Assert.Equal("India", StoreBackedInActivationSource.CountryId);
        Assert.Equal(StoreBackedInActivationSource.CountryId, CountryPack.India.ToString());
    }

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    [InlineData(CountryChoiceState.Off)]
    public void Without_an_intact_activation_the_pipeline_is_exactly_the_layer_below_and_no_india_detector_runs(CountryChoiceState record)
    {
        var rig = MakeRig();
        rig.In.Activation.Value = record;
        rig.In.Choice.Value = CountrySettingObservation.AuthenticatedOn;     // a stray ON choice record does not open the gate

        Assert.Same(rig.BrOwner.CurrentPipeline(), rig.InOwner.CurrentPipeline());
        Assert.DoesNotContain(rig.InOwner.CurrentPipeline().Detect(InText).Candidates, IsIndia);
        Assert.Equal(0, rig.InOwner.BuildCount);
    }

    [Fact]
    public void An_unreadable_activation_is_unverifiable_not_an_exception()
    {
        var rig = MakeRig();
        rig.In.Activation.Throw = true;
        Assert.Equal(InOptInGate.Unverifiable, rig.InOwner.CurrentGate());
        Assert.Same(rig.BrOwner.CurrentPipeline(), rig.InOwner.CurrentPipeline());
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
        rig.In.Activation.Value = CountryChoiceState.On;
        rig.In.Choice.Value = observation;

        Assert.Contains(rig.InOwner.CurrentPipeline().Detect(InText).Candidates, IsIndia);
        rig.In.Choice.Value = CountrySettingObservation.AuthenticatedOff;
        Assert.DoesNotContain(rig.InOwner.CurrentPipeline().Detect(InText).Candidates, IsIndia);
    }

    // Every combination of the four lower packs: India adds its own candidates and changes nothing about text that holds no Indian value.
    [Theory]
    [MemberData(nameof(Combinations))]
    public void India_on_top_of_every_combination_changes_nothing_in_text_without_indian_values(bool us, bool jp, bool uk, bool br)
    {
        var rig = MakeRig();
        if (us) rig.Us.TurnOn();
        if (jp) rig.Jp.TurnOn();
        if (uk) rig.Uk.TurnOn();
        if (br) rig.Br.TurnOn();
        var below = Shape(rig.InOwner.CurrentPipeline().Detect(Others).Candidates);

        rig.In.TurnOn();
        var pipeline = rig.InOwner.CurrentPipeline();

        Assert.Equal(below, Shape(pipeline.Detect(Others).Candidates));
        Assert.Equal(5, pipeline.Detect(InText).Candidates.Count(IsIndia));
        Assert.Same(pipeline, rig.InOwner.CurrentPipeline());      // cached until a gate or an observation changes
    }

    public static TheoryData<bool, bool, bool, bool> Combinations()
    {
        var data = new TheoryData<bool, bool, bool, bool>();
        for (int mask = 0; mask < 16; mask++) data.Add((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0, (mask & 8) != 0);
        return data;
    }

    [Fact]
    public void Turning_india_off_returns_the_lower_packs_results()
    {
        var rig = MakeRig();
        rig.Br.TurnOn();
        rig.Uk.TurnOn();
        rig.In.TurnOn();
        rig.In.Choice.Value = CountrySettingObservation.AuthenticatedOff;

        Assert.DoesNotContain(rig.InOwner.CurrentPipeline().Detect(InText + "\n" + BrText).Candidates, IsIndia);
        Assert.Equal(
            Shape(rig.BrOwner.CurrentPipeline().Detect(Others).Candidates), Shape(rig.InOwner.CurrentPipeline().Detect(Others).Candidates));
    }

    // ------------------------------------------------------------------------------------------------------------------ the same text read by two packs

    private static DetectionPipeline AllOn()
    {
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        rig.In.TurnOn();
        return rig.InOwner.CurrentPipeline();
    }

    // Texts that another family also reads. One candidate covers each, and the detector with the evidence for what the value is wins.
    [Theory]
    [InlineData("연락처 010-1234-5678", "010-1234-5678", "kr.phone")]
    [InlineData("Tel: 07700 900123", "07700 900123", "uk.phone")]
    [InlineData("Aadhaar: 2341 2341 2346", "2341 2341 2346", "in.aadhaar")]
    [InlineData("UPI ID: rahul@okaxis", "rahul@okaxis", "in.upi")]
    [InlineData("contact rahul@example.com", "rahul@example.com", "global.email")]
    [InlineData("order 4111 1111 1111 1111 paid", "4111 1111 1111 1111", "global.card")]
    [InlineData("GSTIN: 27ABCCD1234E1Z5", "27ABCCD1234E1Z5", "in.gstin")]
    [InlineData("PAN: ABCPD1234E", "ABCPD1234E", "in.pan")]
    [InlineData("CPF: 111.444.777-35", "111.444.777-35", "br.cpf")]
    public void A_value_of_two_families_gets_exactly_one_candidate(string text, string value, string detectorId)
    {
        var one = Assert.Single(AllOn().Detect(text).Candidates);
        Assert.Equal(detectorId, one.DetectorId!.Value);
        Assert.Equal(value, text.Substring(one.Span.Start, one.Span.Length));
    }

    [Fact]
    public void A_labelled_vid_that_also_passes_the_card_check_is_covered_once()
    {
        const string text = "VID: 4111 1111 1111 1111";
        var all = AllOn().Detect(text).Candidates;
        var one = Assert.Single(all);
        Assert.Equal("4111 1111 1111 1111", text.Substring(one.Span.Start, one.Span.Length));
    }

    [Fact]
    public void With_india_off_an_aadhaar_number_with_a_label_is_not_read_by_this_pack()
    {
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        Assert.DoesNotContain(rig.InOwner.CurrentPipeline().Detect("Aadhaar: 2341 2341 2346").Candidates, IsIndia);
    }

    [Theory]
    [InlineData("Aadhaar: 2341 2341 2346")]
    [InlineData("send 2341 2341 2346 now")]
    [InlineData("VID: 9123 4567 8901 2345")]
    [InlineData("PAN: ABCPD1234E")]
    [InlineData("GSTIN: 27ABCPD1234E1Z5")]
    [InlineData("Voter ID: ABC1234567")]
    [InlineData("Passport No: A1234567")]
    [InlineData("Driving Licence: MH12 20110012345")]
    [InlineData("A/c No: 50100123456789")]
    [InlineData("+91 98765 43210")]
    [InlineData("Mobile: +91 11 2345 6789")]
    [InlineData("+91 (020) 2345 6789")]
    [InlineData("Flat 402, Sunrise Apartments, MG Road, Bengaluru - 560001")]
    [InlineData("Pincode: 560001")]
    [InlineData("Full Name: Rahul Sharma")]
    [InlineData("Mr. Rahul Sharma")]
    [InlineData("UPI ID: rahul@okaxis")]
    public void With_every_pack_on_each_indian_value_is_protected_exactly_once(string text)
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

    // Review round 1 (Opus): an India value inside an e-mail address must not leave the rest of the address in clear. A Level 3 value covers the whole address (see below), a lower
    // value is left to the address candidate. Every character of the address is inside a candidate, with India on and with India off.
    [Theory]
    [InlineData("mail rahul.ABCPD1234E@gmail.com")]
    [InlineData("Aadhaar: 2341 2341 2346; mail ravi234123412346kumar@gmail.com")]
    [InlineData("VID: 9123 4567 8901 2345 mail ravi.9123456789012345@gmail.com")]
    [InlineData("mail ravi.27ABCPD1234E1Z5@gmail.com")]
    [InlineData("mail ABCPD1234E.ravi@gmail.com")]
    [InlineData("mail ravi-ABCPD1234E-kumar@gmail.com")]
    [InlineData("PAN: ABCPD1234E; mail rahul.abcpd1234e@gmail.com")]
    [InlineData("mail ravi.ABCCD1234E@gmail.com")]
    public void An_email_address_holding_an_india_value_is_covered_whole(string text)
    {
        var address = System.Text.RegularExpressions.Regex.Matches(text, @"[\w.\-]+@gmail\.com").Last();
        foreach (bool indiaOn in new[] { false, true })
        {
            var rig = MakeRig();
            rig.Us.TurnOn();
            rig.Jp.TurnOn();
            rig.Uk.TurnOn();
            rig.Br.TurnOn();
            if (indiaOn) rig.In.TurnOn();
            var candidates = rig.InOwner.CurrentPipeline().Detect(text).Candidates;
            for (int at = address.Index; at < address.Index + address.Length; at++)
            {
                Assert.True(candidates.Any(c => c.Span.Start <= at && at < c.Span.End), $"india {(indiaOn ? "on" : "off")}: position {at} of the address is left in clear");
            }
        }
    }

    // ------------------------------------------------------------------------------------------------------------------ e-mail overlap against the REAL Global detector (review of in1)
    // The question is never "does this look like an address" but "did global.email report a candidate that covers the value". Forms the Global detector accepts must be
    // covered whole (also behind a run of more than 80 characters and in its "(at)" and "(dot)" spellings); forms it rejects must leave the India value at its own level.

    private static readonly string LongRun = new('x', 120);

    public static TheoryData<string> AddressesTheGlobalDetectorAccepts() =>
    [
        "mail ABCPD1234E." + LongRun + "@gmail.com",                          // the value is more than 80 characters away from the "@"
        "mail Aadhaar: 2341 2341 2346 and 234123412346." + LongRun + "@gmail.com",
        "mail ABCPD1234E (at) gmail.com",
        "mail ravi.ABCPD1234E [at] gmail (dot) com",
        "mail ABCPD1234E@gmail(dot)com",
        "mail ABCPD1234E@gmail (dot) com",
        "mail PAN: ABCPD1234E@gmail.com",                                      // a label right before the value: the value ends at the "@"
        "mail Aadhaar: 234123412346@gmail.com",
        "mail ravi.27ABCPD1234E1Z5@gmail.co.in",
        "mail ravi.ABCPD1234E@gmail.com and ravi.2341 2341 2346@x.com",
    ];

    public static TheoryData<string> AddressesTheGlobalDetectorRejects() =>
    [
        "mail ABCPD1234E@gmail.com-",                                          // a trailing hyphen: not an address for the Global detector
        "mail ABCPD1234E@gmail.com1",
        "mail ABCPD1234E@gmail.com@x",
        "mail .ABCPD1234E@gmail.com",                                          // a dangling dot before the local part
        "mail ABCPD1234E@gmail",                                               // no top-level domain
        "follow @ABCPD1234E on X",
        "Aadhaar: 2341 2341 2346@home",
    ];

    private static (IReadOnlyList<DetectionCandidate> Candidates, bool GlobalEmail) Candidates(string text, bool indiaOn)
    {
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        if (indiaOn) rig.In.TurnOn();
        var all = rig.InOwner.CurrentPipeline().Detect(text).Candidates;
        return (all, DetectionPipeline.CreateDefault().Detect(text).Candidates.Any(c => c.PiiType == PiiType.Email));
    }

    private static IReadOnlyList<(int Start, int End)> GlobalAddresses(string text) =>
        DetectionPipeline.CreateDefault().Detect(text).Candidates.Where(c => c.PiiType == PiiType.Email).Select(c => (c.Span.Start, c.Span.End)).ToList();

    [Theory]
    [MemberData(nameof(AddressesTheGlobalDetectorAccepts))]
    public void An_address_the_global_detector_accepts_is_covered_whole_with_india_on(string text)
    {
        Assert.True(Candidates(text, indiaOn: false).GlobalEmail, "the Global detector must accept this form for the case to mean anything");
        foreach (bool indiaOn in new[] { false, true })
        {
            var (all, _) = Candidates(text, indiaOn);
            foreach (var (start, end) in GlobalAddresses(text))
            {
                // every position of every address the Global detector found is inside a candidate (the address itself, or a higher one that covers it)
                for (int at = start; at < end; at++)
                {
                    Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"india {(indiaOn ? "on" : "off")}: position {at} of the address is left in clear");
                }
            }
        }
    }

    // The approved policy (Controller, after in2): a LEVEL 3 India value that overlaps an address the Global detector reports keeps Level 3 and covers the WHOLE address, so that
    // no part of the address stays in clear and the copy still counts as holding a Level 3 value (category settings, trusted targets and exceptions cannot weaken it).
    [Theory]
    [MemberData(nameof(AddressesTheGlobalDetectorAccepts))]
    public void With_india_on_a_level_3_value_that_overlaps_an_address_covers_the_whole_address_at_level_3(string text)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        foreach (var level3 in all.Where(c => IsIndia(c) && c.RiskLevel == RiskLevel.Level3))
        {
            foreach (var (start, end) in GlobalAddresses(text).Where(a => a.Start < level3.Span.End && level3.Span.Start < a.End))
            {
                Assert.True(level3.Span.Start <= start && end <= level3.Span.End, $"the Level 3 value does not cover the whole address: {text}");
            }
        }

        // the address is not ALSO a separate, weaker candidate next to the value
        foreach (var email in all.Where(c => c.DetectorId!.Value == "global.email"))
        {
            Assert.DoesNotContain(all, c => IsIndia(c) && c.RiskLevel == RiskLevel.Level3 && c.Span.Start < email.Span.End && email.Span.Start < c.Span.End);
        }
    }

    [Theory]
    [InlineData("mail rahul.ABCPD1234E@gmail.com", "in.pan", "rahul.ABCPD1234E@gmail.com")]
    [InlineData("ABCPD1234E (at) gmail.com", "in.pan", "ABCPD1234E (at) gmail.com")]
    [InlineData("ABCPD1234E@gmail(dot)com", "in.pan", "ABCPD1234E@gmail(dot)com")]
    [InlineData("mail ravi.27ABCPD1234E1Z5@gmail.co.in", "in.gstin", "ravi.27ABCPD1234E1Z5@gmail.co.in")]
    [InlineData("mail Aadhaar: 234123412346@gmail.com", "in.aadhaar", "234123412346@gmail.com")]
    [InlineData("Aadhaar: 2341 2341 2346@gmail.com", "in.aadhaar", "2341 2341 2346@gmail.com")]      // the address starts inside the value: the whole is one candidate
    [InlineData("VID: 9123 4567 8901 2345@gmail.com", "in.vid", "9123 4567 8901 2345@gmail.com")]
    [InlineData("UPI ID: ravi.ABCPD1234E@okaxis", "in.upi", "ravi.ABCPD1234E@okaxis")]
    public void A_level_3_value_in_or_at_an_address_is_one_level_3_candidate_over_the_whole_address(string text, string detector, string covered)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        var one = Assert.Single(all);
        Assert.Equal(detector, one.DetectorId!.Value);
        Assert.Equal(RiskLevel.Level3, one.RiskLevel);
        Assert.Equal(covered, text.Substring(one.Span.Start, one.Span.Length));
    }

    [Fact]
    public void Two_addresses_each_holding_a_level_3_value_are_each_covered_whole()
    {
        const string text = "ravi.ABCPD1234E@gmail.com and sita.27ABCPD1234E1Z5@mail.co.in";
        var (all, _) = Candidates(text, indiaOn: true);
        Assert.Equal(2, all.Count);
        Assert.All(all, c => Assert.Equal(RiskLevel.Level3, c.RiskLevel));
        Assert.Equal(new[] { "ravi.ABCPD1234E@gmail.com", "sita.27ABCPD1234E1Z5@mail.co.in" }, all.OrderBy(c => c.Span.Start).Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToArray());
    }

    // A Level 3 value next to a plain address, and a Level 2 value inside an address: the plain address stays the Global candidate, the Level 2 value is left to its address.
    [Fact]
    public void A_plain_address_and_a_value_below_level_3_keep_their_existing_handling()
    {
        var (a, _) = Candidates("write to sita@gmail.com about ABCPD1234E", indiaOn: true);
        Assert.Contains(a, c => c.DetectorId!.Value == "global.email");
        Assert.Contains(a, c => c.DetectorId!.Value == "in.pan" && c.RiskLevel == RiskLevel.Level3);

        var (b, _) = Candidates("mail ravi.9876543210@gmail.com", indiaOn: true);        // a bare ten-digit mobile number (Level 2) inside an address
        Assert.Single(b);
        Assert.Equal("global.email", b[0].DetectorId!.Value);
    }

    [Theory]
    [MemberData(nameof(AddressesTheGlobalDetectorRejects))]
    public void A_form_the_global_detector_rejects_leaves_the_india_value_at_level_3(string text)
    {
        Assert.False(Candidates(text, indiaOn: false).GlobalEmail, "the Global detector must reject this form for the case to mean anything");
        var (all, _) = Candidates(text, indiaOn: true);
        var india = Assert.Single(all, IsIndia);
        Assert.Equal(RiskLevel.Level3, india.RiskLevel);
    }

    [Fact]
    public void An_upi_address_keeps_its_own_protection_also_with_an_india_value_inside_it()
    {
        foreach (var (text, expected) in new[] { ("UPI ID: rahul@okaxis", "rahul@okaxis"), ("UPI ID: 9876543210@ybl", "9876543210@ybl"), ("UPI ID: ravi.ABCPD1234E@okaxis", "ravi.ABCPD1234E@okaxis") })
        {
            var (all, _) = Candidates(text, indiaOn: true);
            var one = Assert.Single(all);
            Assert.Equal("in.upi", one.DetectorId!.Value);
            Assert.Equal(RiskLevel.Level3, one.RiskLevel);
            Assert.Equal(expected, text.Substring(one.Span.Start, one.Span.Length));
        }
    }

    // The address lookup runs the Global detector once per scan and searches its spans. (At 20,000 repeats, 1.1 million characters and 60,000 candidates, the shared resolver
    // alone takes about 30 seconds with or without this lookup: the known cost of a very large number of candidates, recorded as an open item, not part of this check.)
    [Theory]
    [InlineData(5_000, true)]
    [InlineData(5_000, false)]
    public void Many_india_values_and_many_addresses_are_scanned_in_bounded_time(int repeats, bool withAddresses)
    {
        string unit = withAddresses ? "Aadhaar: 2341 2341 2346 mail ravi.ABCPD1234E@gmail.com plain.user@gmail.com; " : "Aadhaar: 2341 2341 2346 PAN: ABCPD1234E; ";
        string text = string.Concat(Enumerable.Repeat(unit, repeats));
        var pipeline = AllOn();

        var watch = Stopwatch.StartNew();
        var candidates = pipeline.Detect(text).Candidates;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{repeats} {withAddresses}: {watch.Elapsed}");
        Assert.Equal(repeats, candidates.Count(c => c.DetectorId!.Value == "in.aadhaar"));
        Assert.Equal(withAddresses ? repeats : 0, candidates.Count(c => c.DetectorId!.Value == "global.email"));      // the plain address
        Assert.Equal(repeats, candidates.Count(c => c.DetectorId!.Value == "in.pan"));                                // the PAN (the whole address that holds it, with addresses)
    }

    // Differential against the Global detector on random token soup (fixed seed): with India on, (1) every position of every address the Global detector reports is still inside a
    // candidate, (2) a Level 3 India candidate that overlaps such an address covers all of it, (3) every address the Global detector reports is still reported or covered.
    [Fact]
    public void On_random_soup_india_never_leaves_part_of_an_address_in_clear_and_a_level_3_value_covers_all_of_an_address_it_overlaps()
    {
        string[] tokens =
        [
            "ABCPD1234E", "abcpd1234e", "ABCCD1234E", "2341 2341 2346", "234123412346", "27ABCPD1234E1Z5", "VID: 9123 4567 8901 2345", "Aadhaar: ", "PAN: ", "@", ".", "gmail.com",
            "gmail", "(at)", "[at]", "(dot)", " (dot) ", "-", "_", "ravi", "x.y", "com", " ", " ", "\n", "mail ", new string('q', 90), "9876543210", "+91 98765 43210", "UPI ID: ", "rahul@okaxis",
        ];
        var random = new Random(20261216);
        var rig = MakeRig();
        rig.Us.TurnOn();
        rig.Jp.TurnOn();
        rig.Uk.TurnOn();
        rig.Br.TurnOn();
        var below = rig.InOwner.CurrentPipeline();
        rig.In.TurnOn();
        var on = rig.InOwner.CurrentPipeline();
        for (int n = 0; n < 4000; n++)
        {
            string text = string.Concat(Enumerable.Range(0, random.Next(2, 14)).Select(_ => tokens[random.Next(tokens.Length)]));
            var emailsBelow = below.Detect(text).Candidates.Where(c => c.DetectorId!.Value == "global.email").ToList();
            var all = on.Detect(text).Candidates;
            var emails = all.Where(c => c.DetectorId!.Value == "global.email").ToList();
            var allEmailSpans = DetectionPipeline.CreateDefault().Detect(text).Candidates.Where(c => c.PiiType == PiiType.Email).ToList();

            foreach (var email in allEmailSpans)
            {
                for (int at = email.Span.Start; at < email.Span.End; at++)
                {
                    Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"left in clear at {at}: {text.Replace("\n", "\\n")}");
                }
            }

            foreach (var india in all.Where(c => IsIndia(c) && c.RiskLevel == RiskLevel.Level3))
            {
                foreach (var e in allEmailSpans.Where(e => e.Span.Start < india.Span.End && india.Span.Start < e.Span.End))
                {
                    Assert.True(india.Span.Start <= e.Span.Start && e.Span.End <= india.Span.End, $"a Level 3 value does not cover the whole address: {text.Replace("\n", "\\n")}");
                }
            }

            Assert.True(emailsBelow.Count <= emails.Count + all.Count(IsIndia), $"an address was lost: {text.Replace("\n", "\\n")}");
        }
    }

    // Review of the e-mail change: an address that starts INSIDE an India value (Global reports only its tail) must not cost the value its front. The value keeps the part outside the address.
    [Theory]
    [InlineData("Aadhaar: 2341 2341 2346@gmail.com", "2341 2341 2346")]
    [InlineData("Mobile: 98765 43210@ybl.in", "98765 43210")]
    [InlineData("+91 98765 43210@x.in", "+91 98765 43210")]
    [InlineData("A/c No. 1234 5678 9012@bank.in", "1234 5678 9012")]
    [InlineData("Name: Rahul Sharma.rs@gmail.com", "Rahul Sharma")]
    public void An_address_that_starts_inside_an_india_value_does_not_cost_the_value_its_front(string text, string value)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        int start = text.IndexOf(value, StringComparison.Ordinal);
        for (int at = start; at < start + value.Length; at++)
        {
            if (char.IsWhiteSpace(text[at])) continue;       // the blank between the front of the value and the address stays in the text
            Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"position {at} of the value is left in clear");
        }
    }

    // Review of the Level 3 change (Opus, found with every pack on): a Brazilian phone reading must not consume part of an India value that has its own reading.
    [Theory]
    [InlineData("Mobile: 2341 2341 2346")]
    [InlineData("Tel: 2341 2341 2346")]
    [InlineData("Celular: 2341 2341 2346 ok")]
    public void A_grouped_aadhaar_after_a_phone_label_is_one_candidate_with_every_pack_on(string text)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        var one = Assert.Single(all, c => IsIndia(c));
        Assert.Equal("2341 2341 2346", text.Substring(one.Span.Start, one.Span.Length));
        Assert.DoesNotContain(all, c => !IsIndia(c) && c.Span.Start < one.Span.End && one.Span.Start < c.Span.End);
    }

    // The same label and a real Brazilian phone number (an area code, or the number with its hyphen) is still read as a phone.
    [Theory]
    [InlineData("Celular: 11 91234-5678", "11 91234-5678")]
    [InlineData("Tel: 3456-7890", "3456-7890")]
    [InlineData("Celular: (11) 91234-5678 2024", "(11) 91234-5678")]
    public void A_brazilian_phone_after_a_phone_label_is_still_a_phone(string text, string value)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        Assert.Contains(all, c => c.DetectorId!.Value == "br.phone" && text.Substring(c.Span.Start, c.Span.Length) == value);
    }

    // Review of the Level 3 change (Opus): a name must not end in the middle of an identifier that has its own reading (a PAN that follows it).
    [Theory]
    [InlineData("Name: Rahul ABCPD1234E", "Rahul", "ABCPD1234E")]
    [InlineData("Full Name: Rahul Sharma ABCPD1234E", "Rahul Sharma", "ABCPD1234E")]
    [InlineData("Name: Rahul 27ABCPD1234E1Z5", "Rahul", "27ABCPD1234E1Z5")]
    public void A_name_followed_by_an_identifier_leaves_the_identifier_whole_and_the_name_whole(string text, string name, string identifier)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        // the name is covered whole by a candidate (the India name reading, or another pack's reading of the same label), and the identifier by its own Level 3 candidate
        Assert.Contains(all, c => c.PiiType == PiiType.Name && text.Substring(c.Span.Start, c.Span.Length) == name);
        Assert.Contains(all, c => IsIndia(c) && c.RiskLevel == RiskLevel.Level3 && text.Substring(c.Span.Start, c.Span.Length) == identifier);
    }

    // Review of the Level 3 policy (Opus, in c4e0a9d): two Level 3 values of ONE detector in one address are widened to the same address span and tied on every key; the shared
    // resolver refuses such a tie, so the whole scan failed and nothing in the copy was rewritten. One candidate covers the address.
    [Theory]
    [InlineData("mail ABCPD1234E.ABCPF1235G@x.in")]
    [InlineData("mail ABCPD1234E.ABCPF1235G@x.in and ABCPD1234E.ABCPF1235G@y.in")]
    [InlineData("CPF: 111.444.777-35 CPF: 529.982.247-25 mail 11144477735.52998224725@x.in")]
    [InlineData("PAN: ABCPD1234E ABCPF1235G.ABCPD1234E@x.in tail")]
    public void Two_level_3_values_of_one_detector_in_one_address_do_not_fail_the_scan(string text)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        foreach (var (start, end) in GlobalAddresses(text))
        {
            for (int at = start; at < end; at++) Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"position {at} of the address is left in clear: {text}");
        }

        Assert.Contains(all, c => c.RiskLevel == RiskLevel.Level3);
        var ordered = all.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
    }

    [Fact]
    public void A_dense_input_of_addresses_each_holding_two_level_3_values_of_one_detector_is_scanned_whole()
    {
        string text = string.Concat(Enumerable.Repeat("x.ABCPD1234E.ABCPF1235G@a.in ", 2_000));
        var all = AllOn().Detect(text).Candidates;
        Assert.Equal(2_000, all.Count(c => c.DetectorId!.Value == "in.pan"));
    }

    // Review (Opus): a name that ends in a hyphen or a dot and a number is still a name ("Sharma-2"); only an identifier that goes on with LETTERS and a digit blocks it.
    [Theory]
    [InlineData("Name: Rahul Sharma-2", "Rahul Sharma")]
    [InlineData("Name: Rahul Sharma.2024", "Rahul Sharma")]
    [InlineData("Shri Ramesh Kumar-3", "Ramesh Kumar")]
    public void A_name_followed_by_a_hyphen_or_dot_and_a_number_is_still_one_name(string text, string name)
    {
        var found = InIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text))))
            .Where(c => c.DetectorId!.Value == "in.name").Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();
        Assert.Single(found);
        Assert.StartsWith(name, found[0], StringComparison.Ordinal);
    }

    // The India values (address, phone) glued to the next line through an address (`...411001@a.in.Flat 1`) chain like the Brazilian ones: scanned in bounded time.
    [Theory]
    [InlineData("Flat 1, MG Road, Pune 411001@a.in.")]
    [InlineData("Rua das Flores, 123@a.in.")]
    [InlineData("Mobile: 98765 43210@a.in.")]
    [InlineData("Flat 1, MG Road, Pune 411001@a.in.Rua das Flores, 123@a.in.")]      // two DIFFERENT detectors chain through the addresses
    [InlineData("Rua das Flores, 123@a.in.Flat 1, MG Road, Pune 411001@a.in.")]
    public void Glued_lines_that_chain_through_addresses_are_scanned_in_bounded_time_with_every_pack_on(string unit)
    {
        string text = string.Concat(Enumerable.Repeat(unit, 400_000 / unit.Length));
        var watch = Stopwatch.StartNew();
        var candidates = AllOn().Detect(text).Candidates;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), watch.Elapsed.ToString());
        var ordered = candidates.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
    }

    // A remainder that is only a single initial is not a candidate of its own (the address beside it covers the identifying part).
    [Fact]
    public void A_trivial_remainder_next_to_an_address_is_not_a_candidate()
    {
        var (all, _) = Candidates("Name: R Sharma@x.in", indiaOn: true);
        Assert.DoesNotContain(all, c => IsIndia(c));
        Assert.Contains(all, c => c.DetectorId!.Value == "global.email");
    }

    // A Level 2 value that only partly overlaps an address (the address starts inside it) is protected WHOLE, so that the e-mail setting cannot cut its protected range; the part of
    // the address outside it is an e-mail value of its own (the e-mail category decides it). When the address is longer than the value, the value is widened over the address.
    [Theory]
    [InlineData("Mobile: +91 98765 43210@ybl.in", "+91 98765 43210", "@ybl.in")]
    public void A_level_2_value_that_partly_overlaps_an_address_is_whole_and_the_rest_of_the_address_is_an_email_value(string text, string value, string rest)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        Assert.Contains(all, c => c.DetectorId!.Value == "in.phone" && c.PiiType == PiiType.Phone && text.Substring(c.Span.Start, c.Span.Length) == value);
        Assert.Contains(all, c => c.PiiType == PiiType.Email && text.Substring(c.Span.Start, c.Span.Length) == rest);
        Assert.DoesNotContain(all, c => c.DetectorId!.Value == "global.email");        // the Global address lost to the whole value
        var ordered = all.OrderBy(c => c.Span.Start).ToList();
        for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start);
    }

    [Fact]
    public void An_india_value_that_loses_to_another_pack_candidate_of_its_group_keeps_its_outside_part()
    {
        const string text = "+91 98765 43210@x.inSharma(dot)Rua das Flores, 123, Sao Paulo - SP, 01234-567";
        var (all, _) = Candidates(text, indiaOn: true);
        for (int at = 0; at < "+91 98765 43210".Length; at++)
        {
            if (char.IsWhiteSpace(text[at])) continue;
            Assert.True(all.Any(c => c.Span.Start <= at && at < c.Span.End), $"position {at} ({text[at]}) is left in clear");
        }
    }

    [Theory]
    [InlineData("Mobile: 98765 43210@ybl.in", "98765 43210@ybl.in")]
    [InlineData("Mobile: +91 98765-43210@x.in", "+91 98765-43210@x.in")]
    public void A_level_2_value_that_the_longer_address_would_win_is_widened_over_the_address(string text, string covered)
    {
        var (all, _) = Candidates(text, indiaOn: true);
        var one = Assert.Single(all);
        Assert.Equal("in.phone", one.DetectorId!.Value);
        Assert.Equal(covered, text.Substring(one.Span.Start, one.Span.Length));
    }

    // The G1-4 family, through the whole composed pipeline (the product's own composition, every pack on): a long run is scanned in bounded time and the value after it is
    // still found. The bound is the product's worker stop timeout; it separates linear from quadratic.
    [Theory]
    [InlineData(20_000, "letters")]
    [InlineData(50_000, "letters")]
    [InlineData(100_000, "letters")]
    [InlineData(20_000, "digits")]
    [InlineData(50_000, "digits")]
    [InlineData(100_000, "digits")]
    [InlineData(100_000, "grouped")]
    [InlineData(100_000, "commas")]
    public void A_long_run_through_the_composed_pipeline_is_bounded_and_the_value_after_it_is_found(int size, string shape)
    {
        string run = shape switch
        {
            "letters" => new string('a', size),
            "digits" => new string('1', size),
            "grouped" => string.Concat(Enumerable.Repeat("2341 ", size / 5)),
            _ => string.Concat(Enumerable.Repeat("Flat 1,", size / 7)),
        };
        string prefix = run + "\nAadhaar: ";
        string text = prefix + "2341 2341 2346 and tel +91 98765 43210";
        var pipeline = AllOn();

        var watch = Stopwatch.StartNew();
        var candidates = pipeline.Detect(text).Candidates;
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{shape} {size}: {watch.Elapsed}");
        Assert.Contains(candidates, c => c.DetectorId!.Value == "in.aadhaar" && c.Span.Start == prefix.Length && c.Span.Length == 14);
        Assert.Contains(candidates, c => c.DetectorId!.Value == "in.phone" && text.Substring(c.Span.Start, c.Span.Length) == "+91 98765 43210");
    }
}
