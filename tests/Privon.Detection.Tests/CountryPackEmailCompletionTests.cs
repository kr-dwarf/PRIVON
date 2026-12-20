using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;
using Privon.Detection.Family;

namespace Privon.Detection.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.7, COMMON-WP01). Where a value of a country pack overlaps an e-mail address the Global detector reports, ONE rule holds for every pack (the rule India, Brazil,
// Canada and Australia applied inside their own detectors): a Level 3 value covers the whole address; the part of an address that a value below Level 3 leaves, and no other winner covers,
// is an e-mail candidate of its own. The values here are probes that borrow ids from the closed table (us.mbi, uk.nino, us.address, uk.address, us.phone), so the step is exercised without
// any country grammar, through the real opt-in pipeline (the real Global e-mail detector, the real resolver).
public sealed class CountryPackEmailCompletionTests
{
    private sealed class Probe(DetectorId id, int rank, PiiType type, RiskLevel level, string marker) : IDetector
    {
        public string Name => "Probe(" + id + ")";
        public PiiType PiiType => type;
        public DetectorId Id => id;
        public int ResolutionRank => rank;
        public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

        public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
        {
            var found = new List<DetectionCandidate>();
            string text = context.View.RawText;
            for (int at = text.IndexOf(marker, StringComparison.Ordinal); at >= 0; at = text.IndexOf(marker, at + marker.Length, StringComparison.Ordinal))
                found.Add(new DetectionCandidate(type, new RawSpan(at, marker.Length), level, DetectionConfidence.High, new CanonicalValue(type, marker), Name, id, ResolutionEvidence.S, rank));
            return found;
        }
    }

    private sealed class NoArbiters : IDetectorFamilyArbiterProvider
    {
        public bool TryGetArbiter(string familyName, [MaybeNullWhen(false)] out IDetectorFamilyArbiter arbiter)
        {
            arbiter = null;
            return false;
        }
    }

    private static DetectionPipeline Pipeline(params IDetector[] valueProbes) =>
        new(DetectorRegistry.Create([new EmailDetector(), .. valueProbes]), new NoArbiters(), []);

    private static Probe Ssn(string marker) => new(DetectorId.Create("us.mbi"), 80, PiiType.UsMbi, RiskLevel.Level3, marker);
    private static Probe Nino(string marker) => new(DetectorId.Create("uk.nino"), 37, PiiType.UkNationalInsurance, RiskLevel.Level3, marker);
    private static Probe UsAddress(string marker) => new(DetectorId.Create("us.address"), 330, PiiType.Address, RiskLevel.Level2, marker);
    private static Probe UkAddress(string marker) => new(DetectorId.Create("uk.address"), 336, PiiType.Address, RiskLevel.Level2, marker);

    private static List<(PiiType Type, RiskLevel Level, string Text, string Detector)> Seen(DetectionPipeline pipeline, string text) =>
        pipeline.Detect(text).Candidates.OrderBy(c => c.Span.Start)
            .Select(c => (c.PiiType, c.RiskLevel, text.Substring(c.Span.Start, c.Span.Length), c.DetectorId.Value)).ToList();

    // ------------------------------------------------------------------------------------------------------------------------------- Level 3
    [Theory]
    [InlineData("see MBI123456@mail.test now", "MBI123456", "MBI123456@mail.test")]                    // the value is the front of the address
    [InlineData("see joao.MBI123456@mail.test now", "MBI123456", "joao.MBI123456@mail.test")]          // the value is inside the address
    [InlineData("see joao.MBI123456 (at) mail.test now", "MBI123456", "joao.MBI123456 (at) mail.test")]  // the Global detector's own spelling
    public void ALevel3Value_CoversTheWholeAddressItOverlaps_AndKeepsItsLevelAndIdentity(string text, string marker, string expected)
    {
        var seen = Seen(Pipeline(Ssn(marker)), text);

        var one = Assert.Single(seen);
        Assert.Equal((PiiType.UsMbi, RiskLevel.Level3, expected, "us.mbi"), one);
    }

    [Fact]
    public void ALevel3Value_AtTheEdgeOfAnAddress_TakesNothingBeyondTheAddress()
    {
        const string text = "ref MBI123456@mail.test, then MBI123456 alone.";
        var seen = Seen(Pipeline(Ssn("MBI123456")), text);

        Assert.Equal(["MBI123456@mail.test", "MBI123456"], seen.Select(s => s.Text));
        Assert.All(seen, s => Assert.Equal(RiskLevel.Level3, s.Level));
    }

    [Fact]
    public void TwoLevel3ValuesOfOneAddress_BecomeOneCandidate_WithTheIdentityOfTheFirst_WhetherTheyBelongToOnePackOrTwo()
    {
        const string text = "x MBI123456.AB123456C@mail.test y";
        var seen = Seen(Pipeline(Ssn("MBI123456"), Nino("AB123456C")), text);

        var one = Assert.Single(seen);
        Assert.Equal((PiiType.UsMbi, RiskLevel.Level3, "MBI123456.AB123456C@mail.test", "us.mbi"), one);
    }

    [Fact]
    public void ALevel3Value_ThatAlreadyCoversItsAddress_IsLeftAsItIs()
    {
        const string text = "x MBI123456@mail.test y";
        var plain = Seen(Pipeline(Ssn("MBI123456@mail.test")), text);

        Assert.Equal((PiiType.UsMbi, RiskLevel.Level3, "MBI123456@mail.test", "us.mbi"), Assert.Single(plain));
    }

    [Fact]
    public void AnAddressNoValueTouches_IsTheGlobalDetectorsOwnCandidate()
    {
        var seen = Seen(Pipeline(Ssn("MBI123456")), "MBI123456 and bob@mail.test");

        Assert.Equal(["MBI123456", "bob@mail.test"], seen.Select(s => s.Text));
        Assert.Equal(PiiType.Email, seen[1].Type);
    }

    // ------------------------------------------------------------------------------------------------------------------------------- below Level 3
    [Fact]
    public void ThePartOfAnAddressThatTheValuesOfTwoPacksLeaveBetweenThem_IsAnEmailCandidateOfItsOwn()
    {
        // "Flat 1, MG Road, Pune 411001" (a U.S.-probe address, 28) and "Rua das Flores, 123" (a U.K.-probe address, 19) both overlap the address "411001@a.in.Rua" (15) and are longer than it.
        const string text = "Flat 1, MG Road, Pune 411001@a.in.Rua das Flores, 123 end";
        var seen = Seen(Pipeline(UsAddress("Flat 1, MG Road, Pune 411001"), UkAddress("Rua das Flores, 123")), text);

        Assert.Equal(["Flat 1, MG Road, Pune 411001", "@a.in.", "Rua das Flores, 123"], seen.Select(s => s.Text));
        Assert.Equal([PiiType.Address, PiiType.Email, PiiType.Address], seen.Select(s => s.Type));
        Assert.Equal(RiskLevel.Level2, seen[1].Level);
    }

    [Fact]
    public void AValueBelowLevel3_ThatTheAddressDoesNotTouch_AddsNothing()
    {
        var seen = Seen(Pipeline(UsAddress("Flat 1, MG Road, Pune 411001")), "Flat 1, MG Road, Pune 411001 and bob@mail.test");

        Assert.Equal(["Flat 1, MG Road, Pune 411001", "bob@mail.test"], seen.Select(s => s.Text));
    }

    // ------------------------------------------------------------------------------------------------------------------------------- no country pack
    [Fact]
    public void WithoutAValueOfACountryPack_TheWinnersAreTheGlobalDetectorsOwn()
    {
        var seen = Seen(Pipeline(), "mail bob@mail.test and 010-1234-5678");

        Assert.Equal("bob@mail.test", seen.Single(s => s.Type == PiiType.Email).Text);
    }

    // ------------------------------------------------------------------------------------------------------------------------------- long input
    [Fact]
    public void ManyAddressesWithValuesInThem_AreCoveredInLinearTime()
    {
        string text = string.Concat(Enumerable.Repeat("x MBI123456@mail.test y ", 20_000));
        var pipeline = Pipeline(Ssn("MBI123456"));
        var watch = Stopwatch.StartNew();
        var result = pipeline.Detect(text);
        watch.Stop();

        Assert.Equal(20_000, result.Candidates.Count);
        Assert.All(result.Candidates, c => Assert.Equal(19, c.Span.Length));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"took {watch.Elapsed}");
    }
}
