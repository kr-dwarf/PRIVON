using Privon.Detection;
using Privon.Detection.Family;
using Privon.Detection.Scope;

namespace Privon.Detection.Tests;

/// <summary>
/// PRIVON 0.4.2 (042-UK-WP01). The United Kingdom pack is APPENDED to the closed registry domain, the country-ownership table, the PiiType enum and the alias tables.
/// These tests pin that the append changed nothing that existed: the original 26 (U.S./Korean/Global) and 8 (Japan) id/rank pairs, the 25 earlier PiiType
/// ordinals, ids and stems, and every earlier ownership answer are exactly what they were, while unknown ids are still refused.
/// </summary>
public sealed class UkPackAppendTests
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

    // Restated independently of production code: the 34 pairs that existed before this pack.
    private static readonly (string Id, int Rank)[] Earlier34 =
    [
        ("global.secret", 10), ("global.card", 20), ("kr.rrn", 30), ("kr.bank_account", 40), ("us.atin", 50), ("us.itin", 60), ("us.ssn", 70), ("us.mbi", 80),
        ("us.sevis", 90), ("us.passport", 100), ("us.a_number", 110), ("us.i94", 120), ("us.driver_state_id", 130), ("us.bank_account", 140), ("global.email", 200),
        ("global.ip", 210), ("global.mac", 220), ("global.gps", 230), ("global.path", 240), ("kr.phone", 300), ("us.phone", 310), ("kr.address", 320),
        ("us.address", 330), ("kr.name", 340), ("us.name", 350), ("kr.company", 360),
        ("jp.my_number", 35), ("jp.driver_license", 36), ("jp.passport", 160), ("jp.residence_card", 180), ("jp.bank_account", 190), ("jp.phone", 315),
        ("jp.address", 335), ("jp.name", 355),
    ];

    private static readonly (string Id, int Rank)[] Uk10 =
    [
        ("uk.nino", 37), ("uk.nhs_number", 38), ("uk.chi_number", 39), ("uk.utr", 155), ("uk.passport", 165), ("uk.driving_licence", 166),
        ("uk.bank_account", 195), ("uk.phone", 316), ("uk.address", 336), ("uk.name", 356),
    ];

    [Fact]
    public void Earlier_34_pairs_still_register_at_exactly_their_frozen_ranks()
    {
        var registry = DetectorRegistry.Create(Earlier34.Select(p => (IDetector)new StubDetector(p.Id, p.Rank)).ToList());
        Assert.Equal(34, registry.All.Count);
        foreach (var (id, rank) in Earlier34) Assert.Equal(rank, registry.GetRank(DetectorId.Create(id)));
    }

    [Fact]
    public void Uk_10_register_at_their_exact_ranks_and_every_rank_in_the_combined_table_is_distinct()
    {
        var all = Earlier34.Concat(Uk10).ToList();
        Assert.Equal(44, all.Count);
        Assert.Equal(44, all.Select(p => p.Rank).Distinct().Count());
        Assert.Equal(44, all.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());

        var registry = DetectorRegistry.Create(all.Select(p => (IDetector)new StubDetector(p.Id, p.Rank)).ToList());
        Assert.Equal(44, registry.All.Count);
        foreach (var (id, rank) in Uk10) Assert.Equal(rank, registry.GetRank(DetectorId.Create(id)));
    }

    [Fact]
    public void A_uk_id_with_a_wrong_rank_is_refused_and_an_unlisted_uk_id_is_still_unknown()
    {
        Assert.Throws<DetectorRankMismatchException>(() => DetectorRegistry.Create([new StubDetector("uk.phone", 317)]));
        Assert.Throws<UnknownDetectorIdException>(() => DetectorRegistry.Create([new StubDetector("uk.company", 370)]));
        Assert.Throws<UnknownDetectorIdException>(() => DetectorRegistry.Create([new StubDetector("uk.nino_x", 41)]));
    }

    [Fact]
    public void Ownership_uk_ids_belong_to_the_united_kingdom_and_no_earlier_id_moved()
    {
        var empty = DetectorRegistry.Create([]);
        var arbiter = new EmptyDetectorFamilyArbiterProvider();
        foreach (var (id, _) in Uk10)
        {
            var ok = new CountryPackScope(CountryPack.UnitedKingdom, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            _ = new DetectionPipeline(empty, arbiter, [], [ok]);

            foreach (var other in new[] { CountryPack.UnitedStates, CountryPack.Japan })
            {
                var wrong = new CountryPackScope(other, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
                Assert.Throws<ArgumentException>(() => new DetectionPipeline(empty, arbiter, [], [wrong]));
            }
        }

        foreach (var (id, _) in Earlier34.Where(p => p.Id.StartsWith("us.", StringComparison.Ordinal) || p.Id.StartsWith("jp.", StringComparison.Ordinal)))
        {
            var asUk = new CountryPackScope(CountryPack.UnitedKingdom, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            Assert.Throws<ArgumentException>(() => new DetectionPipeline(empty, arbiter, [], [asUk]));
        }

        // Korean and Global ids have no owner: the UK pack may not require them either.
        foreach (var id in new[] { "kr.phone", "kr.bank_account", "global.email", "global.card" })
        {
            var asUk = new CountryPackScope(CountryPack.UnitedKingdom, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            Assert.Throws<ArgumentException>(() => new DetectionPipeline(empty, arbiter, [], [asUk]));
        }
    }

    [Fact]
    public void Country_pack_enum_keeps_the_earlier_ordinals_and_appends_the_united_kingdom()
    {
        Assert.Equal(0, (int)CountryPack.UnitedStates);
        Assert.Equal(1, (int)CountryPack.Japan);
        Assert.Equal(2, (int)CountryPack.UnitedKingdom);
        Assert.Equal(6, Enum.GetValues<CountryPack>().Length);                       // 0.4.3 appended Brazil = 3, 0.4.4 India = 4, 0.4.5 Canada = 5 (see BrazilPackAppendTests / IndiaPackAppendTests / CanadaPackAppendTests)
        Assert.Equal("UnitedKingdom", CountryPack.UnitedKingdom.ToString());        // the stored country id is the enum name (1-32 ASCII letters)
    }

    [Fact]
    public void Uk_types_have_their_own_stable_ids_and_distinct_ascii_stems()
    {
        (PiiType, string, string)[] uk =
        [
            (PiiType.UkNationalInsurance, "UkNationalInsurance", "NI-NUMBER"), (PiiType.UkHealthNumber, "UkHealthNumber", "HEALTH-NUMBER"),
            (PiiType.UkUtr, "UkUtr", "UTR"), (PiiType.UkPassport, "UkPassport", "UK-PASSPORT"), (PiiType.UkDrivingLicence, "UkDrivingLicence", "UK-LICENCE"),
        ];

        var allStems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in Enum.GetValues<PiiType>()) Assert.True(allStems.Add(AliasLabelProvider.GetLabel(type)), $"duplicate stem for {type}");

        foreach (var (type, id, stem) in uk)
        {
            Assert.Equal(id, PiiTypeIdCodec.ToStableId(type));
            Assert.True(PiiTypeIdCodec.TryFromStableId(id, out var back));
            Assert.Equal(type, back);
            Assert.Equal(stem, AliasLabelProvider.GetLabel(type));
            Assert.Equal(stem, AliasFamilyTable.FrozenTokenStem(AliasFamilyTable.FamilyOf(type)));
        }
    }

    [Fact]
    public void Earlier_types_keep_their_ids_and_stems()
    {
        Assert.Equal("MY-NUMBER", AliasLabelProvider.GetLabel(PiiType.JpMyNumber));
        Assert.Equal("RESIDENCE-CARD", AliasLabelProvider.GetLabel(PiiType.JpResidenceCard));
        Assert.Equal("전화번호", AliasLabelProvider.GetLabel(PiiType.Phone));
        Assert.Equal("계좌", AliasLabelProvider.GetLabel(PiiType.BankAccount));
        Assert.Equal("JpDriverLicense", PiiTypeIdCodec.ToStableId(PiiType.JpDriverLicense));
    }
}
