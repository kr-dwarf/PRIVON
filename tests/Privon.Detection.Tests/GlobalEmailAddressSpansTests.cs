using System.Diagnostics;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.Detection.Tests;

// SYNTHETIC DATA ONLY. The spans of the addresses the real Global e-mail detector reports, as a country pack asks for them.
public sealed class GlobalEmailAddressSpansTests
{
    private static DetectionContext Context(string text) => new(NormalizedView.Build(text));

    [Fact]
    public void Overlapping_ReturnsExactlyTheAddressesTheDetectorReports_InPositionOrder()
    {
        const string text = "a one@x.com mid two@y.co.in end";
        var reported = new EmailDetector().Detect(Context(text)).Select(c => (c.Span.Start, c.Span.End)).OrderBy(x => x.Start).ToList();

        Assert.Equal(2, reported.Count);
        Assert.Equal(reported, GlobalEmailAddressSpans.Overlapping(Context(text), 0, text.Length));
        Assert.Equal([reported[1]], GlobalEmailAddressSpans.Overlapping(Context(text), reported[1].Start + 1, reported[1].Start + 3));
        Assert.Empty(GlobalEmailAddressSpans.Overlapping(Context(text), reported[0].End, reported[1].Start));       // the text between them
    }

    [Theory]
    [InlineData("see ABCPD1234E@gmail.com now", "ABCPD1234E", "ABCPD1234E@gmail.com")]                     // the value is the front of the address
    [InlineData("see ravi.ABCPD1234E@gmail.com now", "ABCPD1234E", "ravi.ABCPD1234E@gmail.com")]           // the value is inside the address
    [InlineData("see ABCPD1234E (at) gmail.com now", "ABCPD1234E", "ABCPD1234E (at) gmail.com")]           // the Global detector's own "(at)" spelling
    [InlineData("see ABCPD1234E@gmail.com- now", "ABCPD1234E", "ABCPD1234E")]                              // a form the Global detector rejects: the value is unchanged
    [InlineData("see ABCPD1234E now", "ABCPD1234E", "ABCPD1234E")]                                         // no address at all
    public void Widen_ReturnsTheValueTogetherWithEveryAddressThatOverlapsIt(string text, string value, string expected)
    {
        int start = text.IndexOf(value, StringComparison.Ordinal);
        var (from, length) = GlobalEmailAddressSpans.Widen(Context(text), start, value.Length);

        Assert.Equal(expected, text.Substring(from, length));
    }

    [Fact]
    public void Widen_ForAValueThatEndsInsideTheAddress_AlsoCoversTheAddress()
    {
        const string text = "Aadhaar: 2341 2341 2346@gmail.com";
        int start = text.IndexOf("2341 2341 2346", StringComparison.Ordinal);
        var (from, length) = GlobalEmailAddressSpans.Widen(Context(text), start, "2341 2341 2346".Length);

        Assert.Equal("2341 2341 2346@gmail.com", text.Substring(from, length));
    }

    // Scanned once per context and searched, not rescanned per lookup: many lookups over a text with many addresses stay linear in practice.
    [Fact]
    public void ManyLookups_OverManyAddresses_AreFast()
    {
        string text = string.Concat(Enumerable.Repeat("x a@b.in ", 20_000));
        var context = Context(text);
        var watch = Stopwatch.StartNew();
        int found = 0;
        for (int at = 0; at + 9 <= text.Length; at += 9) found += GlobalEmailAddressSpans.Overlapping(context, at, at + 9).Count;
        watch.Stop();

        Assert.Equal(20_000, found);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
    }

    // ------------------------------------------------------------------------------------------------------------------ RemoveSameLevelTies
    private const string Text = "0123456789 abcdefghij klmnopqrst";

    private static DetectionCandidate C(int start, int length, RiskLevel level = RiskLevel.Level2) =>
        new(PiiType.Email, new RawSpan(start, length), level, DetectionConfidence.Medium, new CanonicalValue(PiiType.Email, "v"), "t", DetectorId.Create("br.cnpj"), ResolutionEvidence.S, 10);

    [Fact]
    public void RemoveSameLevelTies_LeavesDisjointCandidatesAndDifferentLengthsUntouched()
    {
        var disjoint = new[] { C(0, 5), C(6, 4), C(11, 10) };
        Assert.Equal(disjoint, GlobalEmailAddressSpans.RemoveSameLevelTies(disjoint, Text));

        var nested = new[] { C(0, 10), C(2, 4) };                 // a shorter candidate inside a longer one: no tie, the resolver keeps the longer
        Assert.Equal(nested, GlobalEmailAddressSpans.RemoveSameLevelTies(nested, Text).OrderBy(c => c.Span.Start));
    }

    [Fact]
    public void RemoveSameLevelTies_KeepsTheEarlierOfTwoEqualLengthOverlappingCandidates_AndTrimsTheOther()
    {
        var result = GlobalEmailAddressSpans.RemoveSameLevelTies([C(8, 10), C(0, 10)], Text).OrderBy(c => c.Span.Start).ToList();

        Assert.Equal(2, result.Count);
        Assert.Equal(new RawSpan(0, 10), result[0].Span);
        Assert.Equal(18, result[1].Span.End);
        Assert.True(result[1].Span.Start >= 10);
    }

    [Fact]
    public void RemoveSameLevelTies_DropsAnIdenticalCopy_AndNeverTouchesOtherLevels()
    {
        Assert.Single(GlobalEmailAddressSpans.RemoveSameLevelTies([C(0, 10), C(0, 10)], Text));
        var differentLevels = new[] { C(0, 10, RiskLevel.Level3), C(5, 10) };
        Assert.Equal(2, GlobalEmailAddressSpans.RemoveSameLevelTies(differentLevels, Text).Count);
    }
}
