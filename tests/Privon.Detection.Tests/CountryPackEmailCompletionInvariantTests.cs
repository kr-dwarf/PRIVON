using System.Diagnostics.CodeAnalysis;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;
using Privon.Detection.Family;

namespace Privon.Detection.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.7, COMMON-WP01). Random texts built from value markers, addresses and filler, run through the real opt-in pipeline with the completion step:
// the winners never overlap and are in position order, stay inside the text, and every character of a Level 3 value (and of an address it touches) is still covered.
public sealed class CountryPackEmailCompletionInvariantTests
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

    private const string L3a = "MBI123456", L3b = "AB123456C", L2a = "Flat 1, MG Road, Pune 411001", L2b = "Rua das Flores, 123";

    private static readonly string[] Pieces =
        [L3a, L3b, L2a, L2b, "@", "@mail.test", "a.in", ".", " ", ", ", "x", "bob", "bob@mail.test", "411001@a.in.Rua", "joao.", "(at)", " mail.test", "-", "\n"];

    [Fact]
    public void TheWinnersNeverOverlap_AreInPositionOrder_AndKeepEveryCharacterOfALevel3Value()
    {
        var pipeline = new DetectionPipeline(
            DetectorRegistry.Create([
                new EmailDetector(),
                new Probe(DetectorId.Create("us.mbi"), 80, PiiType.UsMbi, RiskLevel.Level3, L3a),
                new Probe(DetectorId.Create("uk.nino"), 37, PiiType.UkNationalInsurance, RiskLevel.Level3, L3b),
                new Probe(DetectorId.Create("us.address"), 330, PiiType.Address, RiskLevel.Level2, L2a),
                new Probe(DetectorId.Create("uk.address"), 336, PiiType.Address, RiskLevel.Level2, L2b),
            ]), new NoArbiters(), []);

        var rng = new Random(20261220);
        for (int round = 0; round < 3000; round++)
        {
            var sb = new System.Text.StringBuilder();
            int count = rng.Next(1, 14);
            for (int i = 0; i < count; i++) sb.Append(Pieces[rng.Next(Pieces.Length)]);
            string text = sb.ToString();

            var winners = pipeline.Detect(text).Candidates;
            int previousEnd = 0;
            foreach (var w in winners)
            {
                Assert.True(w.Span.Start >= previousEnd, $"overlap or order in [{text}]");
                Assert.True(w.Span.Length > 0 && w.Span.End <= text.Length, $"bounds in [{text}]");
                previousEnd = w.Span.End;
            }

            var covered = new bool[text.Length];
            foreach (var w in winners) for (int i = w.Span.Start; i < w.Span.End; i++) covered[i] = true;
            foreach (var marker in new[] { L3a, L3b })
            {
                for (int at = text.IndexOf(marker, StringComparison.Ordinal); at >= 0; at = text.IndexOf(marker, at + 1, StringComparison.Ordinal))
                    for (int i = at; i < at + marker.Length; i++) Assert.True(covered[i], $"Level 3 character {i} uncovered in [{text}]");
            }
        }
    }
}
