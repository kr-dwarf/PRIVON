using Privon.Detection;
using Privon.Detection.Scope;

namespace Privon.Detection.Tests;

/// <summary>
/// PRIVON 0.4.1 (041-JP-WP01). The Japan pack is APPENDED to the closed registry domain, the country-ownership table, the PiiType enum and the alias
/// tables. These tests pin that the append changed nothing that existed: the original 26 id/rank pairs, the 21 original PiiType ordinals and stems, and the
/// U.S. / Korean / Global ownership answers are exactly what they were, while unknown ids are still refused.
/// </summary>
public sealed class JapanPackAppendTests
{
    private sealed class StubDetector(string id, int rank) : IDetector
    {
        public string Name => "Stub";
        public PiiType PiiType => PiiType.Phone;
        public DetectorId Id { get; } = DetectorId.Create(id);
        public int ResolutionRank => rank;
        public DetectorReadinessState Readiness => DetectorReadinessState.Ready;
        public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context) => [];
    }

    // The original 26 pairs, restated independently of production code (same oracle as BridgeRegistryRankTests).
    private static readonly (string Id, int Rank)[] Original26 =
    [
        ("global.secret", 10), ("global.card", 20), ("kr.rrn", 30), ("kr.bank_account", 40), ("us.atin", 50), ("us.itin", 60), ("us.ssn", 70),
        ("us.mbi", 80), ("us.sevis", 90), ("us.passport", 100), ("us.a_number", 110), ("us.i94", 120), ("us.driver_state_id", 130), ("us.bank_account", 140),
        ("global.email", 200), ("global.ip", 210), ("global.mac", 220), ("global.gps", 230), ("global.path", 240), ("kr.phone", 300), ("us.phone", 310),
        ("kr.address", 320), ("us.address", 330), ("kr.name", 340), ("us.name", 350), ("kr.company", 360),
    ];

    private static readonly (string Id, int Rank)[] Japan8 =
    [
        ("jp.my_number", 35), ("jp.driver_license", 36), ("jp.passport", 160), ("jp.residence_card", 180), ("jp.bank_account", 190),
        ("jp.phone", 315), ("jp.address", 335), ("jp.name", 355),
    ];

    [Fact]
    public void Original_26_pairs_still_register_at_exactly_their_frozen_ranks()
    {
        var registry = DetectorRegistry.Create(Original26.Select(p => (IDetector)new StubDetector(p.Id, p.Rank)).ToList());
        Assert.Equal(26, registry.All.Count);
        foreach (var (id, rank) in Original26) Assert.Equal(rank, registry.GetRank(DetectorId.Create(id)));
    }

    [Fact]
    public void Japan_8_register_at_their_exact_ranks_and_every_rank_in_the_combined_table_is_distinct()
    {
        var all = Original26.Concat(Japan8).ToList();
        Assert.Equal(34, all.Count);
        Assert.Equal(34, all.Select(p => p.Rank).Distinct().Count());
        Assert.Equal(34, all.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());

        var registry = DetectorRegistry.Create(all.Select(p => (IDetector)new StubDetector(p.Id, p.Rank)).ToList());
        Assert.Equal(34, registry.All.Count);
        foreach (var (id, rank) in Japan8) Assert.Equal(rank, registry.GetRank(DetectorId.Create(id)));
    }

    [Fact]
    public void A_japan_id_with_a_wrong_rank_is_refused_and_an_unlisted_jp_id_is_still_unknown()
    {
        Assert.Throws<DetectorRankMismatchException>(() => DetectorRegistry.Create([new StubDetector("jp.phone", 316)]));
        Assert.Throws<UnknownDetectorIdException>(() => DetectorRegistry.Create([new StubDetector("jp.company", 370)]));
        Assert.Throws<UnknownDetectorIdException>(() => DetectorRegistry.Create([new StubDetector("jp.my_number_x", 37)]));
    }

    [Fact]
    public void Ownership_table_answers_are_unchanged_for_every_existing_id_and_japan_ids_belong_to_japan()
    {
        // The table is internal; the observable behaviour is the scope construction, which refuses a required detector not owned by the pack.
        foreach (var (id, _) in Japan8)
        {
            var ok = new CountryPackScope(CountryPack.Japan, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            _ = new DetectionPipeline(
                DetectorRegistry.Create([]), new Privon.Detection.Family.EmptyDetectorFamilyArbiterProvider(), [], [ok]);

            var wrongPack = new CountryPackScope(CountryPack.UnitedStates, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            Assert.Throws<ArgumentException>(() => new DetectionPipeline(
                DetectorRegistry.Create([]), new Privon.Detection.Family.EmptyDetectorFamilyArbiterProvider(), [], [wrongPack]));
        }

        foreach (var (id, _) in Original26.Where(p => p.Id.StartsWith("us.", StringComparison.Ordinal)))
        {
            var us = new CountryPackScope(CountryPack.UnitedStates, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            _ = new DetectionPipeline(DetectorRegistry.Create([]), new Privon.Detection.Family.EmptyDetectorFamilyArbiterProvider(), [], [us]);

            var asJapan = new CountryPackScope(CountryPack.Japan, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            Assert.Throws<ArgumentException>(() => new DetectionPipeline(
                DetectorRegistry.Create([]), new Privon.Detection.Family.EmptyDetectorFamilyArbiterProvider(), [], [asJapan]));
        }

        // Korean and Global ids have NO owner: neither pack may require them.
        foreach (var id in new[] { "kr.phone", "kr.bank_account", "global.email", "global.card" })
        {
            var asJapan = new CountryPackScope(CountryPack.Japan, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            Assert.Throws<ArgumentException>(() => new DetectionPipeline(
                DetectorRegistry.Create([]), new Privon.Detection.Family.EmptyDetectorFamilyArbiterProvider(), [], [asJapan]));
        }
    }

    [Fact]
    public void Country_pack_enum_keeps_united_states_at_zero_and_appends_japan()
    {
        Assert.Equal(0, (int)CountryPack.UnitedStates);
        Assert.Equal(1, (int)CountryPack.Japan);
        // 0.4.2 appended UnitedKingdom = 2, 0.4.3 Brazil = 3 and 0.4.4 India = 4, 0.4.5 Canada = 5, 0.4.6 Australia = 6 (see UkPackAppendTests / BrazilPackAppendTests / IndiaPackAppendTests / CanadaPackAppendTests); ordinals 0 and 1 are unchanged.
        Assert.Equal(7, Enum.GetValues<CountryPack>().Length);
    }

    [Fact]
    public void Original_21_stable_ids_and_stems_are_unchanged()
    {
        (PiiType, string, string)[] original =
        [
            (PiiType.Phone, "Phone", "전화번호"), (PiiType.Email, "Email", "이메일"), (PiiType.ResidentRegistrationNumber, "ResidentRegistrationNumber", "주민등록번호"),
            (PiiType.CardNumber, "CardNumber", "카드번호"), (PiiType.BankAccountNumber, "BankAccountNumber", "계좌번호"), (PiiType.Secret, "Secret", "비밀정보"),
            (PiiType.IpAddress, "IpAddress", "IP주소"), (PiiType.MacAddress, "MacAddress", "MAC주소"), (PiiType.GpsCoordinate, "GpsCoordinate", "GPS좌표"),
            (PiiType.Name, "Name", "이름"), (PiiType.Address, "Address", "주소"), (PiiType.UsSsn, "UsSsn", "SSN"), (PiiType.UsItin, "UsItin", "ITIN"),
            (PiiType.UsAtin, "UsAtin", "ATIN"), (PiiType.UsMbi, "UsMbi", "MBI"), (PiiType.UsPassport, "UsPassport", "여권번호"),
            (PiiType.UsANumber, "UsANumber", "A-NUMBER"), (PiiType.UsI94, "UsI94", "I-94"), (PiiType.UsSevis, "UsSevis", "SEVIS"),
            (PiiType.UsDriverStateId, "UsDriverStateId", "운전면허번호"), (PiiType.BankAccount, "BankAccount", "계좌"),
        ];

        foreach (var (type, id, stem) in original)
        {
            Assert.Equal(id, PiiTypeIdCodec.ToStableId(type));
            Assert.Equal(stem, AliasLabelProvider.GetLabel(type));
            Assert.Equal(stem, AliasFamilyTable.FrozenTokenStem(AliasFamilyTable.FamilyOf(type)));
        }
    }

    [Fact]
    public void Japan_types_have_their_own_stable_ids_and_ascii_stems()
    {
        (PiiType, string, string)[] japan =
        [
            (PiiType.JpMyNumber, "JpMyNumber", "MY-NUMBER"), (PiiType.JpPassport, "JpPassport", "JP-PASSPORT"),
            (PiiType.JpDriverLicense, "JpDriverLicense", "JP-LICENSE"), (PiiType.JpResidenceCard, "JpResidenceCard", "RESIDENCE-CARD"),
        ];

        foreach (var (type, id, stem) in japan)
        {
            Assert.Equal(id, PiiTypeIdCodec.ToStableId(type));
            Assert.True(PiiTypeIdCodec.TryFromStableId(id, out var back));
            Assert.Equal(type, back);
            Assert.Equal(stem, AliasLabelProvider.GetLabel(type));
            Assert.Equal(stem, AliasFamilyTable.FrozenTokenStem(AliasFamilyTable.FamilyOf(type)));
            Assert.All(stem, ch => Assert.True(ch < 128));
            Assert.Equal("[" + stem + "1]", new AliasIdentity(AliasFamilyTable.FamilyOf(type), 1).CanonicalContractToken);
        }
    }
}
