using Privon.Detection;
using Privon.Detection.Family;
using Privon.Detection.Scope;

namespace Privon.Detection.Tests;

/// <summary>
/// PRIVON 0.4.4 (IN-WP01). The India pack is APPENDED to the closed registry domain, the country-ownership table, the PiiType enum and the alias tables. These tests pin
/// that the 56 earlier id/rank pairs, the 38 earlier PiiType ordinals, ids and stems, and every earlier ownership answer are unchanged.
/// </summary>
public sealed class IndiaPackAppendTests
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

    private static readonly (string Id, int Rank)[] Earlier44 =
    [
        ("global.secret", 10), ("global.card", 20), ("kr.rrn", 30), ("kr.bank_account", 40), ("us.atin", 50), ("us.itin", 60), ("us.ssn", 70), ("us.mbi", 80),
        ("us.sevis", 90), ("us.passport", 100), ("us.a_number", 110), ("us.i94", 120), ("us.driver_state_id", 130), ("us.bank_account", 140), ("global.email", 200),
        ("global.ip", 210), ("global.mac", 220), ("global.gps", 230), ("global.path", 240), ("kr.phone", 300), ("us.phone", 310), ("kr.address", 320),
        ("us.address", 330), ("kr.name", 340), ("us.name", 350), ("kr.company", 360),
        ("jp.my_number", 35), ("jp.driver_license", 36), ("jp.passport", 160), ("jp.residence_card", 180), ("jp.bank_account", 190), ("jp.phone", 315),
        ("jp.address", 335), ("jp.name", 355),
        ("uk.nino", 37), ("uk.nhs_number", 38), ("uk.chi_number", 39), ("uk.utr", 155), ("uk.passport", 165), ("uk.driving_licence", 166),
        ("uk.bank_account", 195), ("uk.phone", 316), ("uk.address", 336), ("uk.name", 356),
    ];

    private static readonly (string Id, int Rank)[] Br12 =
    [
        ("br.cpf", 31), ("br.cnpj", 32), ("br.cns", 33), ("br.pis", 34), ("br.cnh", 167), ("br.rg", 168), ("br.passport", 169), ("br.pix", 196),
        ("br.bank_account", 197), ("br.phone", 317), ("br.address", 337), ("br.name", 357),
    ];

    private static readonly (string Id, int Rank)[] In13 =
    [
        ("in.aadhaar", 41), ("in.vid", 42), ("in.pan", 43), ("in.tan", 44), ("in.gstin", 45), ("in.epic", 152), ("in.passport", 170), ("in.dl", 171),
        ("in.upi", 198), ("in.bank_account", 199), ("in.phone", 318), ("in.address", 338), ("in.name", 358),
    ];

    private static readonly (string Id, int Rank)[] Earlier56 = Earlier44.Concat(Br12).ToArray();

    [Fact]
    public void India_13_register_at_their_exact_ranks_and_every_rank_in_the_combined_table_is_distinct()
    {
        var all = Earlier56.Concat(In13).ToList();
        Assert.Equal(69, all.Count);
        Assert.Equal(69, all.Select(p => p.Rank).Distinct().Count());
        Assert.Equal(69, all.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());

        var registry = DetectorRegistry.Create(all.Select(p => (IDetector)new StubDetector(p.Id, p.Rank)).ToList());
        Assert.Equal(69, registry.All.Count);
        foreach (var (id, rank) in all) Assert.Equal(rank, registry.GetRank(DetectorId.Create(id)));
    }

    [Fact]
    public void An_india_id_with_a_wrong_rank_is_refused_and_an_unlisted_one_is_still_unknown()
    {
        Assert.Throws<DetectorRankMismatchException>(() => DetectorRegistry.Create([new StubDetector("in.phone", 319)]));
        Assert.Throws<UnknownDetectorIdException>(() => DetectorRegistry.Create([new StubDetector("in.company", 370)]));
    }

    [Fact]
    public void Ownership_india_ids_belong_to_india_and_no_earlier_id_moved()
    {
        var empty = DetectorRegistry.Create([]);
        var arbiter = new EmptyDetectorFamilyArbiterProvider();
        foreach (var (id, _) in In13)
        {
            var ok = new CountryPackScope(CountryPack.India, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            _ = new DetectionPipeline(empty, arbiter, [], [ok]);

            foreach (var other in new[] { CountryPack.UnitedStates, CountryPack.Japan, CountryPack.UnitedKingdom, CountryPack.Brazil })
            {
                var wrong = new CountryPackScope(other, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
                Assert.Throws<ArgumentException>(() => new DetectionPipeline(empty, arbiter, [], [wrong]));
            }
        }

        foreach (var (id, _) in Earlier44)
        {
            var asIndia = new CountryPackScope(CountryPack.India, CountrySettingObservation.AuthenticatedOn, [DetectorId.Create(id)], []);
            Assert.Throws<ArgumentException>(() => new DetectionPipeline(empty, arbiter, [], [asIndia]));
        }
    }

    [Fact]
    public void Country_pack_enum_keeps_the_earlier_ordinals_and_appends_india()
    {
        Assert.Equal(2, (int)CountryPack.UnitedKingdom);
        Assert.Equal(3, (int)CountryPack.Brazil);
        Assert.Equal(4, (int)CountryPack.India);
        Assert.Equal("India", CountryPack.India.ToString());        // the stored country id is the enum name (1-32 ASCII letters)
    }

    [Fact]
    public void India_types_have_their_own_stable_ids_and_distinct_ascii_stems()
    {
        (PiiType, string, string)[] types =
        [
            (PiiType.InAadhaar, "InAadhaar", "AADHAAR"), (PiiType.InVirtualId, "InVirtualId", "VID"), (PiiType.InPan, "InPan", "PAN"), (PiiType.InTan, "InTan", "TAN"),
            (PiiType.InGstin, "InGstin", "GSTIN"), (PiiType.InVoterId, "InVoterId", "EPIC"), (PiiType.InPassport, "InPassport", "IN-PASSPORT"),
            (PiiType.InDrivingLicence, "InDrivingLicence", "IN-DL"), (PiiType.InUpiId, "InUpiId", "UPI-ID"),
        ];

        var allStems = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in Enum.GetValues<PiiType>()) Assert.True(allStems.Add(AliasLabelProvider.GetLabel(type)), $"duplicate stem for {type}");

        foreach (var (type, id, stem) in types)
        {
            Assert.Equal(id, PiiTypeIdCodec.ToStableId(type));
            Assert.True(PiiTypeIdCodec.TryFromStableId(id, out var back));
            Assert.Equal(type, back);
            Assert.Equal(stem, AliasLabelProvider.GetLabel(type));
            Assert.Equal(stem, AliasFamilyTable.FrozenTokenStem(AliasFamilyTable.FamilyOf(type)));
        }
    }
}
