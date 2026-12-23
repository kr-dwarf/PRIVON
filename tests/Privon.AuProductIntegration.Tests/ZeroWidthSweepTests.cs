using Privon.Core;
using Privon.Detection;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.9 -- text copied from web pages can hold invisible zero-width characters inside a value. They are not part of what the user reads: whatever is protected
// without one must be protected, at the same characters, with one anywhere in the line. All values are synthetic.
public class ZeroWidthSweepTests
{
    private static readonly char[] Invisible = [(char)0x200B, (char)0x200C, (char)0x200D, (char)0xFEFF];

    private static List<IDetector> Detectors(System.Reflection.Assembly assembly) =>
        assembly.GetTypes()
            .Where(type => typeof(IDetector).IsAssignableFrom(type) && type is { IsAbstract: false, IsInterface: false } && type.GetConstructor(Type.EmptyTypes) is not null)
            .Select(type => (IDetector)Activator.CreateInstance(type)!)
            .ToList();

    private static SortedSet<int> Covered(List<IDetector> detectors, string text)
    {
        var covered = new SortedSet<int>();
        foreach (var detector in detectors)
        {
            foreach (var candidate in new DetectionPipeline([detector]).Detect(text).Candidates)
            {
                for (int i = candidate.Span.Start; i < candidate.Span.Start + candidate.Span.Length; i++)
                {
                    if (!char.IsWhiteSpace(text[i]) && !Invisible.Contains(text[i])) covered.Add(i);
                }
            }
        }

        return covered;
    }

    [Theory]
    [MemberData(nameof(NoBreakSpaceSweepTests.Packs), MemberType = typeof(NoBreakSpaceSweepTests))]
    public void ZeroWidthCharacters_NeverLeaveMoreInTheClear(string pack)
    {
        var detectors = Detectors(NoBreakSpaceSweepTests.Assembly(pack));
        var lost = new List<string>();
        int meaningful = 0;

        foreach (var line in NoBreakSpaceSweepTests.Lines)
        {
            var expected = Covered(detectors, line);
            if (expected.Count == 0) continue;
            meaningful++;

            for (int at = 0; at <= line.Length; at++)
            {
                var blank = Invisible[at % Invisible.Length];
                var dirty = line.Insert(at, blank.ToString());
                var want = expected.Select(i => i >= at ? i + 1 : i);
                var missing = want.Except(Covered(detectors, dirty)).ToList();
                if (missing.Count > 0) lost.Add($"U+{(int)blank:X4} at {at} in \"{line}\": left \"{string.Concat(missing.Select(i => dirty[i]))}\"");
            }

            // one between every two characters
            var everywhere = string.Join(((char)0x200B).ToString(), line.ToCharArray());
            var stillMissing = expected.Select(i => i * 2).Except(Covered(detectors, everywhere)).ToList();
            if (stillMissing.Count > 0) lost.Add($"everywhere in \"{line}\": left \"{string.Concat(stillMissing.Select(i => everywhere[i]))}\"");
        }

        Assert.True(meaningful >= 3, $"only {meaningful} lines are read by {pack}");
        Assert.True(lost.Count == 0, $"({lost.Count})\n" + string.Join("\n", lost));
    }

    // What the character was glued to must stay protected: here the text is only a value's boundary because of the invisible character.
    [Theory]
    [InlineData("ca", "SIN: 123 456 782{0}999", "123 456 782")]
    [InlineData("au", "TFN: 123 456 782{0}999", "123 456 782")]
    public void AValueThatEndsAtAZeroWidthCharacter_StaysProtected(string pack, string format, string value)
    {
        var detectors = Detectors(NoBreakSpaceSweepTests.Assembly(pack));
        var text = string.Format(format, (char)0x200B);

        var covered = Covered(detectors, text);

        int start = text.IndexOf(value, StringComparison.Ordinal);
        Assert.All(Enumerable.Range(start, value.Length).Where(i => text[i] != ' '), i => Assert.Contains(i, covered));
    }

    // Every pack in one pipeline, with an e-mail address glued to the line: the shared resolver and the e-mail cover rules see candidates of both readings.
    [Fact]
    public void AllPacksTogether_WithAnAddressBesideTheValue_NeverThrowAndNeverLeaveMoreInTheClear()
    {
        var detectors = new[] { "global", "au", "br", "ca", "in", "jp", "uk", "us" }.SelectMany(pack => Detectors(NoBreakSpaceSweepTests.Assembly(pack))).ToList();
        var lost = new List<string>();
        var pipeline = new DetectionPipeline(detectors);
        SortedSet<int> All(string text) =>
        [
            .. pipeline.Detect(text).Candidates.SelectMany(c => Enumerable.Range(c.Span.Start, c.Span.Length))
                .Where(i => !char.IsWhiteSpace(text[i]) && !Invisible.Contains(text[i])),
        ];

        foreach (var value in NoBreakSpaceSweepTests.Lines)
        {
            foreach (var line in new[] { value, value + "@mail.test", "user@mail.test " + value })
            {
                // Known limit of the shared detectors, unchanged by the packs: a Korean phone number glued to an e-mail address overlaps it, and one of the two loses
                // characters with or without an invisible character ("010 1234 5678@mail.test").
                if (value == "연락처 010 1234 5678" && line == value + "@mail.test") continue;

                var expected = All(line);
                for (int at = 0; at <= line.Length; at++)
                {
                    var dirty = line.Insert(at, ((char)0x200B).ToString());
                    var missing = expected.Select(i => i >= at ? i + 1 : i).Except(All(dirty)).ToList();
                    if (missing.Count > 0) lost.Add($"at {at} in \"{line}\": left \"{string.Concat(missing.Select(i => dirty[i]))}\"");
                }
            }
        }

        Assert.True(lost.Count == 0, $"({lost.Count})\n" + string.Join("\n", lost.Take(60)));
    }

    // The whole U.S. pipeline, with the taxpayer-family arbitration that collects its attempts separately from the detectors.
    [Theory]
    [InlineData("SSN: 321-54-9{0}876")]
    [InlineData("SS{0}N: 321-54-9876")]
    [InlineData("SSN: {0}321{0}-54-9876{0}")]
    public void TheUsTaxpayerFamily_ReadsThroughZeroWidthCharacters(string format)
    {
        var pipeline = Privon.UsProductIntegration.UsOptInPipeline.Create();
        var clean = Assert.Single(pipeline.Detect("SSN: 321-54-9876").Candidates, c => c.PiiType == PiiType.UsSsn);
        var text = string.Format(format, (char)0x200B);

        var candidate = Assert.Single(pipeline.Detect(text).Candidates, c => c.PiiType == PiiType.UsSsn);

        Assert.Equal(clean.Canonical, candidate.Canonical);
        Assert.Equal(text.IndexOf('3'), candidate.Span.Start);
        Assert.Equal(text.LastIndexOf('6') + 1, candidate.Span.Start + candidate.Span.Length);
    }
}
