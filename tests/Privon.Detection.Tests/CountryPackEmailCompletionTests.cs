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
    private sealed class Probe(DetectorId id, int rank, PiiType type, RiskLevel level, string marker, ResolutionEvidence evidence = ResolutionEvidence.S) : IDetector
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
                found.Add(new DetectionCandidate(type, new RawSpan(at, marker.Length), level, DetectionConfidence.High, new CanonicalValue(type, marker), Name, id, evidence, rank));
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

    // ------------------------------------------------------------------------------------------------------------------------------- D2: values the shared resolver would lose to a longer address
    private static Probe UkPhone(string marker) => new(DetectorId.Create("uk.phone"), 316, PiiType.Phone, RiskLevel.Level2, marker);
    private static Probe UsPhone(string marker) => new(DetectorId.Create("us.phone"), 310, PiiType.Phone, RiskLevel.Level2, marker);

    private static bool[] Covered(DetectionPipeline pipeline, string text, Func<(PiiType Type, string DetectorId), bool>? only = null)
    {
        var covered = new bool[text.Length];
        foreach (var c in pipeline.Detect(text).Candidates.Where(c => only is null || only((c.PiiType, c.DetectorId.Value))))
            for (int i = c.Span.Start; i < c.Span.End; i++) covered[i] = true;
        return covered;
    }

    [Theory]
    [InlineData("Tel: 020 7946 0123@mail.test", "020 7946 0123")]               // the value (13) is shorter than the address "0123@mail.test" is long (14)... and reaches into it
    [InlineData("Call 020 7946 0123@mail.test now", "020 7946 0123")]
    public void AUkValueBelowLevel3_ThatTheLongerAddressWouldWin_IsProtectedWhole_AndNothingOfEitherIsLeft(string text, string marker)
    {
        var covered = Covered(Pipeline(UkPhone(marker)), text);
        int at = text.IndexOf(marker, StringComparison.Ordinal);
        int addressEnd = at + text[at..].IndexOf("mail.test", StringComparison.Ordinal) + "mail.test".Length;
        for (int i = at; i < addressEnd; i++) Assert.True(covered[i], $"character {i} ('{text[i]}') of [{text}] is not covered");

        // the value is protected AS the value (not left to the address), whatever the e-mail category says
        Assert.Contains(Pipeline(UkPhone(marker)).Detect(text).Candidates, c => c.PiiType == PiiType.Phone && c.Span.Start == at && c.Span.Length >= marker.Length);
    }

    [Fact]
    public void AUsValueBelowLevel3_ThatTheLongerAddressWouldWin_IsProtectedWhole_AndNothingOfEitherIsLeft()
    {
        const string text = "Tel: (212) 555-1212@mail.test";
        var pipeline = Pipeline(UsPhone("(212) 555-1212"));
        var covered = Covered(pipeline, text);
        for (int i = 5; i < text.Length; i++) Assert.True(covered[i], $"character {i} is not covered");
        Assert.Contains(pipeline.Detect(text).Candidates, c => c.PiiType == PiiType.Phone);
    }

    [Fact]
    public void AValueBelowLevel3_WhollyInsideAnAddress_IsStillLeftToTheAddress()
    {
        const string text = "mail joao.7946012345.x@mail.test";
        var seen = Seen(Pipeline(UkPhone("7946012345")), text);

        Assert.Equal(PiiType.Email, Assert.Single(seen).Type);
    }

    [Fact]
    public void AValueOfAnotherCountry_IsNotCutByTheUsAndUkRule()
    {
        // A probe borrowing a India/Brazil id is a pack that cuts its own values: the step must not apply a second time.
        var india = new Probe(DetectorId.Create("in.address"), 338, PiiType.Address, RiskLevel.Level2, "Flat 1, MG Road, Pune 411001");
        var seen = Seen(Pipeline(india), "Flat 1, MG Road, Pune 411001@a.in. end");

        Assert.Equal(["Flat 1, MG Road, Pune 411001", "@a.in"], seen.Select(s => s.Text));
    }

    // ------------------------------------------------------------------------------------------------------------------------------- D2b: a Global Level 3 winner and a country Level 3 value that lost to it
    private static DetectionPipeline WithGlobalLevel3(params IDetector[] valueProbes) =>
        new(DetectorRegistry.Create([new EmailDetector(), new ResidentRegistrationNumberDetector(), new CardNumberDetector(), .. valueProbes]), new NoArbiters(), []);

    [Theory]
    [InlineData("900101-1234567.ABCPD1234E@mail.test", "1234567.ABC")]               // a resident number; a country value starts inside it and reaches out, and is shorter
    [InlineData("4111 1111 1111 1111.ABCPD1234E@mail.test", "1111.ABC")]               // a card number, the same
    public void AGlobalLevel3Winner_WithACountryLevel3ValueThatLostToItInTheSameAddress_CoversTheWholeAddress(string text, string lostValue)
    {
        // The country value overlaps the Global winner, is shorter than it and so LOSES the overlap (the shared resolver keeps the longer Level 3 candidate); it is inside the address.
        var seen = Seen(WithGlobalLevel3(Ssn(lostValue)), text);

        var one = Assert.Single(seen);
        Assert.Equal(text, one.Text);
        Assert.Equal(RiskLevel.Level3, one.Level);
        Assert.NotEqual("us.mbi", one.Detector);                                // the identity is the winner's
    }

    [Fact]
    public void AGlobalLevel3Winner_InAnAddressWithNoCountryValue_IsLeftAsBefore()
    {
        var seen = Seen(WithGlobalLevel3(Ssn("ABCPD1234E")), "900101-1234567.joao@mail.test and ABCPD1234E");

        Assert.Contains(seen, s => s.Detector == "kr.rrn" && s.Text == "900101-1234567");
        Assert.DoesNotContain(seen, s => s.Text.Contains("mail.test", StringComparison.Ordinal) && s.Level == RiskLevel.Level3);
    }

    // ------------------------------------------------------------------------------------------------------------------------------- review (Opus): D2 must not lose what the address protected before
    [Theory]
    [InlineData("Tel: 020 7946 0123(at)010-1234-5678.uk")]                    // an obfuscated address that also holds a Global phone number
    [InlineData("Tel: 020 7946 0123(at)010-1234-5678.Tel: 020 7946 0123")]
    public void AUkValueThatReachesIntoAnAddressHoldingAnotherGlobalValue_NeverLeavesLessProtectedThanBefore(string text)
    {
        var pipeline = new DetectionPipeline(
            DetectorRegistry.Create([new EmailDetector(), new PhoneDetector(), UkPhone("020 7946 0123")]), new NoArbiters(), []);
        var covered = Covered(pipeline, text);
        int at = text.IndexOf("0123(at)", StringComparison.Ordinal);
        int end = text.IndexOf(".uk", StringComparison.Ordinal) is var uk and >= 0 ? uk + 3 : text.IndexOf("5678.", StringComparison.Ordinal) + 4;
        for (int i = at; i < end; i++) Assert.True(covered[i], $"character {i} ('{text[i]}') of [{text}] is not covered");
    }
}
