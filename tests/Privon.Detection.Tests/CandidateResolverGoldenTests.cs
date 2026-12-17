using System.Security.Cryptography;
using System.Text;
using Privon.Core;
using Privon.Detection;

namespace Privon.Detection.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.4, G1-4 candidate-dense input). The resolver of the opt-in detector families (CandidateResolver, R0-R6) kept an exact-duplicate list scan and an
// all-pairs overlap graph; both were made near-linear. Its result must not change in any way. The digests below were produced by the PREVIOUS implementation on a fixed corpus of
// random inputs full of exact duplicates, ties, adjacent and nested spans, legacy and contract candidates, and mixed sets (including the sets the resolver refuses with an
// ambiguity or span error: the refusal is part of the digest). The new implementation must reproduce every digest.
public sealed class CandidateResolverGoldenTests
{
    private static readonly PiiType[] Types = [PiiType.Phone, PiiType.Email, PiiType.Name, PiiType.Address, PiiType.Secret];
    private static readonly RiskLevel[] Levels = [RiskLevel.Level1, RiskLevel.Level2, RiskLevel.Level3];
    private static readonly DetectionConfidence[] Confidences = [DetectionConfidence.Low, DetectionConfidence.Medium, DetectionConfidence.High];
    private static readonly ResolutionEvidence[] Evidences = [ResolutionEvidence.S, ResolutionEvidence.C, ResolutionEvidence.JOrP, ResolutionEvidence.SCJP];
    private static readonly string[] Ids = ["a.one", "a.two", "b.one", "global.email", "global.phone"];

    private static DetectionCandidate Make(Random random, int rawLength)
    {
        var type = Types[random.Next(Types.Length)];
        int length = random.Next(1, Math.Min(rawLength, 14) + 1);
        int start = random.Next(0, rawLength - length + 1);
        bool contract = random.Next(3) != 0;
        string? canonical = random.Next(8) == 0 ? null : $"c{random.Next(4)}";
        return new DetectionCandidate(
            type, new RawSpan(start, length), Levels[random.Next(Levels.Length)], Confidences[random.Next(Confidences.Length)],
            canonical is null ? null : new CanonicalValue(type, canonical), "golden",
            contract ? DetectorId.Create(Ids[random.Next(Ids.Length)]) : default,
            contract ? Evidences[random.Next(Evidences.Length)] : ResolutionEvidence.NotModelled,
            contract ? random.Next(1, 5) : int.MaxValue);
    }

    private static string Line(DetectionCandidate c) =>
        $"{c.Span.Start}+{c.Span.Length}/{c.PiiType}/{c.RiskLevel}/{c.Confidence}/{c.Evidence}/{c.ResolutionRank}/{(c.DetectorId.HasValue ? c.DetectorId.Value : "-")}/{c.Canonical?.Value ?? "~"}";

    private static string Describe(ResolutionInput input)
    {
        var text = new StringBuilder();
        try
        {
            var result = CandidateResolver.Resolve(input);
            foreach (var s in result.Winners) text.Append("S ").Append(Line(s)).Append('\n');
            foreach (var x in result.Suppressed) text.Append("X ").Append(Line(x.Candidate)).Append(" <").Append(x.Reason).Append("< ").Append(Line(x.SuppressedBy)).Append('\n');
        }
        catch (Exception e)
        {
            text.Append("E ").Append(e.GetType().Name).Append(": ").Append(e.Message).Append('\n');
        }

        return text.ToString();
    }

    private static string[] Digests(int seed, int inputs, int chunk, int maxRaw = 90, int maxCount = 24)
    {
        var random = new Random(seed);
        var digests = new List<string>();
        var text = new StringBuilder();
        for (int i = 0; i < inputs; i++)
        {
            int rawLength = random.Next(1, maxRaw);
            int count = random.Next(0, maxCount);
            var candidates = new List<DetectionCandidate>();
            for (int k = 0; k < count; k++)
            {
                var c = Make(random, rawLength);
                candidates.Add(c);
                if (random.Next(6) == 0) candidates.Add(c with { });                        // an exact duplicate (a separate object)
            }

            text.Append("#").Append(i).Append('\n').Append(Describe(new ResolutionInput(candidates, rawLength)));
            if ((i + 1) % chunk == 0)
            {
                digests.Add(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString()))).Substring(0, 16));
                text.Clear();
            }
        }

        return [.. digests];
    }

    // 4,000 inputs in 20 chunks of 200: 480 resolved without suppression, 2,837 resolved with suppression, 683 refused with an ambiguity error.
    private static readonly string[] Golden = ["1F05DE589FB17E43","7D83485E30232036","BB0D9620C7021A84","54D706CE49E10E93","6A35376C3DE4A7B4","922A1A027D3A0531","A712595B00E2A7A0","B5ECA2A9C39AAF27","857C43731B93CBB3","6CEB3154103EEAFF","A04CDB40AC653B45","28AAB437940664EC","DAAD9099D2C4E011","25507AA12FC2287D","7A8F6FA5358A8180","3495EBD33DBF9659","EAA10C8E406D2CAB","CB07E8CB1E4062D2","CF8B4F28B9114AFD","771AE55E76C46186"];

    // 600 larger inputs (up to 160 candidates over up to 900 characters): 313 refused with an ambiguity error, 260 resolved with suppression, 27 resolved without.
    private static readonly string[] GoldenLarge = ["053565F13657653F", "2C6C2C5B96B0A0A5", "4416854AD8DFE15D", "563971A89BE7E9E5", "632C38DBBE174137", "F03F54C4BE2D8973"];

    [Fact]
    public void TheResultIsExactlyThePreviousOne_OnTheLargerCorpus()
    {
        var actual = Digests(20261218, 600, 100, maxRaw: 900, maxCount: 160);
        Assert.Equal(GoldenLarge.Length, actual.Length);
        for (int i = 0; i < GoldenLarge.Length; i++) Assert.True(GoldenLarge[i] == actual[i], $"inputs {i * 100}..{i * 100 + 99}: digest {actual[i]} differs from the previous implementation's {GoldenLarge[i]}");
    }

    [Fact]
    public void TheResultIsExactlyThePreviousOne_OnTheFixedCorpus()
    {
        var actual = Digests(20261217, 4000, 200);
        Assert.Equal(Golden.Length, actual.Length);
        for (int i = 0; i < Golden.Length; i++) Assert.True(Golden[i] == actual[i], $"inputs {i * 200}..{i * 200 + 199}: digest {actual[i]} differs from the previous implementation's {Golden[i]}");
    }

    [Fact]
    public void ManyDisjointCandidates_AreResolvedInBoundedTime_AndAllSurvive()
    {
        const int count = 60_000;
        var candidates = new List<DetectionCandidate>(count);
        for (int i = 0; i < count; i++)
        {
            candidates.Add(new DetectionCandidate(PiiType.Email, new RawSpan(i * 7, 6), RiskLevel.Level2, DetectionConfidence.Medium,
                new CanonicalValue(PiiType.Email, "a@b.in"), "dense", DetectorId.Create("global.email"), ResolutionEvidence.S, 10));
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = CandidateResolver.Resolve(new ResolutionInput(candidates, count * 7));
        watch.Stop();

        Assert.Equal(count, result.Winners.Count);
        Assert.Empty(result.Suppressed);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
    }

    [Fact]
    public void ManyOverlappingPairs_AreResolvedInBoundedTime()
    {
        // every position holds a weaker candidate inside a stronger one: 30,000 components of two, 30,000 suppressed
        const int pairs = 30_000;
        var candidates = new List<DetectionCandidate>(pairs * 2);
        for (int i = 0; i < pairs; i++)
        {
            candidates.Add(new DetectionCandidate(PiiType.Email, new RawSpan(i * 10, 8), RiskLevel.Level2, DetectionConfidence.Medium,
                new CanonicalValue(PiiType.Email, "a@b.in"), "dense", DetectorId.Create("global.email"), ResolutionEvidence.S, 10));
            candidates.Add(new DetectionCandidate(PiiType.Phone, new RawSpan(i * 10 + 1, 4), RiskLevel.Level1, DetectionConfidence.Medium,
                new CanonicalValue(PiiType.Phone, "010"), "dense", DetectorId.Create("global.phone"), ResolutionEvidence.S, 20));
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = CandidateResolver.Resolve(new ResolutionInput(candidates, pairs * 10));
        watch.Stop();

        Assert.Equal(pairs, result.Winners.Count);
        Assert.Equal(pairs, result.Suppressed.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
    }

    // One huge overlap group (every span overlaps its neighbours): R3 and R4 inside a group are near-linear, and the result is the greedy one.
    [Fact]
    public void ManyCandidatesInOneOverlapGroup_AreResolvedInBoundedTime()
    {
        const int count = 40_000;
        var candidates = new List<DetectionCandidate>(count);
        for (int i = 0; i < count; i++)
        {
            bool strong = i % 2 == 0;
            candidates.Add(new DetectionCandidate(strong ? PiiType.Email : PiiType.Phone, new RawSpan(i * 5, strong ? 8 : 6), strong ? RiskLevel.Level2 : RiskLevel.Level1, DetectionConfidence.Medium,
                new CanonicalValue(strong ? PiiType.Email : PiiType.Phone, "v"), "dense", DetectorId.Create(strong ? "global.email" : "a.one"), strong ? ResolutionEvidence.S : ResolutionEvidence.C, 10 + (i % 2)));
        }

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = CandidateResolver.Resolve(new ResolutionInput(candidates, count * 5 + 10));
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(4), watch.Elapsed.ToString());
        Assert.Equal(count / 2, result.Winners.Count(w => w.RiskLevel == RiskLevel.Level2));
        Assert.Equal(result.Winners.Count + result.Suppressed.Count, count);
    }

    [Fact]
    public void AnAmbiguousPairInsideALargeGroup_IsStillRefused()
    {
        var candidates = new List<DetectionCandidate>();
        for (int i = 0; i < 40; i++)
        {
            candidates.Add(new DetectionCandidate(PiiType.Email, new RawSpan(i * 5, 8), RiskLevel.Level2, DetectionConfidence.Medium,
                new CanonicalValue(PiiType.Email, $"v{i}"), "dense", DetectorId.Create("a.one"), ResolutionEvidence.S, 10));
        }

        Assert.Throws<UnresolvableCandidateTieException>(() => CandidateResolver.Resolve(new ResolutionInput(candidates, 300)));
    }
}
