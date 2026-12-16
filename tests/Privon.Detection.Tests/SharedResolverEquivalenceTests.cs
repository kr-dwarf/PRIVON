using System.Diagnostics;
using System.Text;
using Privon.Core;
using Privon.Detection;

namespace Privon.Detection.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.4, G1-4 candidate-dense input). OverlapResolver.Resolve and AliasReplacer.Apply grew faster than linearly with the number of candidates (an
// "any accepted candidate overlaps" scan per candidate; one Remove and Insert in a StringBuilder per replacement). Both were rewritten to be near-linear; their results must be
// EXACTLY the previous ones. The previous implementations are kept here, verbatim, as the reference, and compared on random inputs full of ties, duplicates and adjacent spans.
public sealed class SharedResolverEquivalenceTests
{
    // ------------------------------------------------------------------------------------------------------------------ reference: the previous OverlapResolver
    private static IReadOnlyList<DetectionCandidate> ReferenceResolve(IReadOnlyList<DetectionCandidate> candidates)
    {
        if (candidates.Count <= 1) return candidates;

        var ordered = candidates
            .OrderByDescending(c => c.RiskLevel)
            .ThenByDescending(c => c.Confidence)
            .ThenByDescending(c => c.Span.Length)
            .ToList();

        var accepted = new List<DetectionCandidate>(ordered.Count);
        foreach (var candidate in ordered)
        {
            bool overlaps = accepted.Any(a => a.Span.OverlapsWith(candidate.Span));
            if (!overlaps) accepted.Add(candidate);
        }

        return accepted;
    }

    private static DetectionCandidate Candidate(PiiType type, int start, int length, RiskLevel level, DetectionConfidence confidence, string name = "T") =>
        new(type, new RawSpan(start, length), level, confidence, new CanonicalValue(type, $"v{start}-{length}-{name}"), name);

    private static readonly PiiType[] Types = [PiiType.Phone, PiiType.Email, PiiType.Name, PiiType.Address];
    private static readonly RiskLevel[] Levels = [RiskLevel.Level1, RiskLevel.Level2, RiskLevel.Level3];
    private static readonly DetectionConfidence[] Confidences = [DetectionConfidence.Low, DetectionConfidence.Medium, DetectionConfidence.High];

    private static List<DetectionCandidate> RandomCandidates(Random random, int count, int span, int maxLength, int minLength = 1)
    {
        var list = new List<DetectionCandidate>(count);
        for (int i = 0; i < count; i++)
        {
            list.Add(Candidate(
                Types[random.Next(Types.Length)], random.Next(span), random.Next(minLength, maxLength + 1),
                Levels[random.Next(Levels.Length)], Confidences[random.Next(Confidences.Length)], $"d{random.Next(3)}"));
        }

        return list;
    }

    private static void AssertSameSequence(IReadOnlyList<DetectionCandidate> expected, IReadOnlyList<DetectionCandidate> actual, string what)
    {
        Assert.True(expected.Count == actual.Count, $"{what}: {expected.Count} expected, {actual.Count} actual");
        for (int i = 0; i < expected.Count; i++) Assert.True(ReferenceEquals(expected[i], actual[i]), $"{what}: position {i} differs");
    }

    [Fact]
    public void OverlapResolver_GivesExactlyThePreviousResult_AndOrder_OnRandomInputsFullOfTies()
    {
        var random = new Random(20261217);
        for (int round = 0; round < 3000; round++)
        {
            // a small coordinate space makes duplicate spans, equal keys, adjacency and containment common
            var input = RandomCandidates(random, random.Next(0, 70), span: random.Next(5, 120), maxLength: random.Next(1, 25));
            AssertSameSequence(ReferenceResolve(input), OverlapResolver.Resolve(input), $"round {round}");
        }
    }

    [Fact]
    public void OverlapResolver_KeepsTheInputOrderAsTheFinalTieBreak_ForIdenticalKeys()
    {
        // identical level, confidence and length, overlapping: the first in the input wins, as before; adjacent spans do not overlap
        var a = Candidate(PiiType.Phone, 10, 5, RiskLevel.Level2, DetectionConfidence.High, "a");
        var b = Candidate(PiiType.Email, 12, 5, RiskLevel.Level2, DetectionConfidence.High, "b");
        var c = Candidate(PiiType.Name, 15, 5, RiskLevel.Level2, DetectionConfidence.High, "c");      // adjacent to a, overlaps b
        AssertSameSequence(ReferenceResolve([a, b, c]), OverlapResolver.Resolve([a, b, c]), "abc");
        AssertSameSequence(ReferenceResolve([b, a, c]), OverlapResolver.Resolve([b, a, c]), "bac");
        AssertSameSequence(ReferenceResolve([c, b, a]), OverlapResolver.Resolve([c, b, a]), "cba");
        Assert.Equal([a, c], OverlapResolver.Resolve([a, b, c]));
    }

    [Fact]
    public void OverlapResolver_WithAnEmptyOrNegativeSpan_StillGivesThePreviousResult()
    {
        var random = new Random(7);
        for (int round = 0; round < 500; round++)
        {
            var input = RandomCandidates(random, random.Next(2, 30), span: 40, maxLength: 10, minLength: -2);
            AssertSameSequence(ReferenceResolve(input), OverlapResolver.Resolve(input), $"round {round}");
        }
    }

    [Fact]
    public void OverlapResolver_OnALargeSetWithManyOverlaps_GivesThePreviousResult()
    {
        var random = new Random(99);
        var input = RandomCandidates(random, 6000, span: 60_000, maxLength: 40);
        AssertSameSequence(ReferenceResolve(input), OverlapResolver.Resolve(input), "large");
    }

    [Theory]
    [InlineData(57_000)]
    [InlineData(120_000)]
    public void OverlapResolver_OnVeryManyDisjointCandidates_IsFast(int count)
    {
        var input = new List<DetectionCandidate>(count);
        for (int i = 0; i < count; i++) input.Add(Candidate(PiiType.Email, i * 7, 6, RiskLevel.Level2, DetectionConfidence.Medium));
        var watch = Stopwatch.StartNew();
        var result = OverlapResolver.Resolve(input);
        watch.Stop();

        Assert.Equal(count, result.Count);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
    }

    [Fact]
    public void OverlapResolver_OnVeryManyOverlappingChains_IsFast_AndKeepsTheStrongest()
    {
        // every candidate overlaps its neighbours: long chains of overlapping spans with growing level
        const int count = 60_000;
        var input = new List<DetectionCandidate>(count);
        for (int i = 0; i < count; i++) input.Add(Candidate(PiiType.Phone, i * 4, 6, i % 3 == 0 ? RiskLevel.Level3 : RiskLevel.Level2, DetectionConfidence.High));
        var watch = Stopwatch.StartNew();
        var result = OverlapResolver.Resolve(input);
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), watch.Elapsed.ToString());
        AssertSameSequence(ReferenceResolve(input.Take(4_000).ToList()), OverlapResolver.Resolve(input.Take(4_000).ToList()), "prefix");
        Assert.Equal(count / 3, result.Count(c => c.RiskLevel == RiskLevel.Level3));
    }

    // ------------------------------------------------------------------------------------------------------------------ reference: the previous AliasReplacer replacement step
    private static AliasAssignment Protect(PiiType type, int start, int length, int number) =>
        new(new CandidatePolicyDecision(
                new EvaluatedCandidate(Candidate(type, start, length, RiskLevel.Level2, DetectionConfidence.High), TrustState.Untrusted), CandidateDisposition.Protect),
            new AliasToken(type, number, $"[{AliasLabelProvider.GetLabel(type)}{number}]"));

    // The previous Phase 2, verbatim: strictly Start descending, Remove then Insert in a StringBuilder.
    private static string ReferenceApply(string raw, IReadOnlyList<AliasAssignment> assignments)
    {
        var toReplace = assignments.Select(a => (Span: a.Decision.Candidate.Candidate.Span, Token: a.Alias!.Value.Value)).ToList();
        if (toReplace.Count == 0) return raw;
        var builder = new StringBuilder(raw);
        foreach (var (span, token) in toReplace.OrderByDescending(r => r.Span.Start))
        {
            builder.Remove(span.Start, span.Length);
            builder.Insert(span.Start, token);
        }

        return builder.ToString();
    }

    [Fact]
    public void AliasReplacer_GivesExactlyThePreviousString_OnRandomDisjointSpans()
    {
        var random = new Random(20261218);
        for (int round = 0; round < 3000; round++)
        {
            int length = random.Next(0, 200);
            string raw = new string(Enumerable.Range(0, length).Select(_ => (char)('a' + random.Next(26))).ToArray());
            // disjoint spans, sometimes adjacent, sometimes at the very start or end, sometimes the whole text
            var assignments = new List<AliasAssignment>();
            int at = 0, number = 0;
            while (at < length)
            {
                int gap = random.Next(0, 4) == 0 ? 0 : random.Next(0, 12);
                int start = at + gap;
                if (start >= length) break;
                int len = random.Next(1, Math.Min(25, length - start) + 1);
                assignments.Add(Protect(Types[random.Next(Types.Length)], start, len, ++number));
                at = start + len;
            }

            // the order of the assignments in the list never matters
            var shuffled = assignments.OrderBy(_ => random.Next()).ToList();
            Assert.Equal(ReferenceApply(raw, shuffled), AliasReplacer.Apply(raw, shuffled));
        }
    }

    [Fact]
    public void AliasReplacer_KeepsTheNonProtectedAssignmentsAndTheUnchangedPartsExactly()
    {
        const string raw = "AAA PHONE BBB EMAIL CCC NAME";
        var protect1 = Protect(PiiType.Phone, 4, 5, 1);
        var protect2 = Protect(PiiType.Name, 24, 4, 1);        // reaches the very end of the text
        var bypass = new AliasAssignment(new CandidatePolicyDecision(new EvaluatedCandidate(Candidate(PiiType.Email, 14, 5, RiskLevel.Level2, DetectionConfidence.High), TrustState.Trusted), CandidateDisposition.Bypass), null);
        Assert.Equal("AAA [전화번호1] BBB EMAIL CCC [이름1]", AliasReplacer.Apply(raw, [protect2, bypass, protect1]));
    }

    [Fact]
    public void AliasReplacer_StillRefusesOverlappingOrOutOfRangeSpans_BeforeChangingAnything()
    {
        Assert.Throws<ArgumentException>(() => AliasReplacer.Apply("0123456789", [Protect(PiiType.Phone, 0, 5, 1), Protect(PiiType.Email, 4, 3, 1)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => AliasReplacer.Apply("0123456789", [Protect(PiiType.Phone, 0, 5, 1), Protect(PiiType.Email, 8, 5, 1)]));
    }

    [Fact]
    public void AliasReplacer_OnVeryManyReplacements_IsFast_AndExact()
    {
        const int count = 57_000;
        string raw = string.Concat(Enumerable.Repeat("a@b.in ", count));
        var assignments = new List<AliasAssignment>(count);
        for (int i = 0; i < count; i++) assignments.Add(Protect(PiiType.Email, i * 7, 6, i + 1));

        var watch = Stopwatch.StartNew();
        string result = AliasReplacer.Apply(raw, assignments);
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), watch.Elapsed.ToString());
        Assert.Equal(ReferenceApply(raw.Substring(0, 7 * 400), assignments.Take(400).ToList()), AliasReplacer.Apply(raw.Substring(0, 7 * 400), assignments.Take(400).ToList()));
        Assert.StartsWith("[이메일1] [이메일2] [이메일3] ", result, StringComparison.Ordinal);
        Assert.EndsWith($"[이메일{count}] ", result, StringComparison.Ordinal);
    }
}
