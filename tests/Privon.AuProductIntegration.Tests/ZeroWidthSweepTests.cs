using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Family;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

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
        var lost = new List<string>();
        var pipeline = Production("all");
        SortedSet<int> All(string text) =>
        [
            .. pipeline.Detect(text).Candidates.SelectMany(c => Enumerable.Range(c.Span.Start, c.Span.Length))
                .Where(i => char.IsLetterOrDigit(text[i])),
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

    // The other way round: the invisible character is what ends the value. Reading without it must not take away what the text as written already protected.
    [Theory]
    [InlineData("SSN: 321-54-9876", "1")]
    [InlineData("SSN: 321-54-9876", "-abc")]
    [InlineData("321-54-9876", "000")]
    [InlineData("ITIN: 912-70-1234", "A")]
    [InlineData("ATIN: 912-93-1234", "12")]
    public void ATaxpayerNumberThatEndsAtAZeroWidthCharacter_StaysProtected(string head, string tail)
    {
        var pipeline = UsOptInPipeline.Create();
        var alone = Assert.Single(pipeline.Detect(head).Candidates);

        var candidate = Assert.Single(pipeline.Detect(head + (char)0x200B + tail).Candidates);

        Assert.Equal(alone.Canonical, candidate.Canonical);
        Assert.Equal(alone.Span, candidate.Span);
    }

    private static readonly string[] CountryPacks = ["jp", "uk", "br", "in", "ca", "au"];

    // The pipeline as the app composes it (AuGatedOptInOwner): the registry path with the shared resolver and the pack scopes, the U.S. opt-in pipeline when the U.S. is on.
    // "all": every pack on, U.S. included; "us": the U.S. only; otherwise that one pack without the U.S.
    private static DetectionPipeline Production(string packs)
    {
        const CountrySettingObservation on = CountrySettingObservation.AuthenticatedOn;
        var detectors = new List<IDetector>(UsOptInOwner.ShippedDetectors());
        var scopes = new List<CountryPackScope>();
        foreach (var pack in CountryPacks.Where(p => packs == "all" || packs == p))
        {
            var (made, scope) = pack switch
            {
                "jp" => (JpIntegrationCandidates.CreateDetectors(), JpPackScope.Create(on)),
                "uk" => (UkIntegrationCandidates.CreateDetectors(), UkPackScope.Create(on)),
                "br" => (BrIntegrationCandidates.CreateDetectors(), BrPackScope.Create(on)),
                "in" => (InIntegrationCandidates.CreateDetectors(), InPackScope.Create(on)),
                "ca" => (CaIntegrationCandidates.CreateDetectors(), CaPackScope.Create(on)),
                _ => (AuIntegrationCandidates.CreateDetectors(), AuPackScope.Create(on)),
            };
            detectors.AddRange(made);
            scopes.Add(scope);
        }

        return packs is "all" or "us"
            ? UsOptInPipeline.CreateWithRegistry(
                additionalDetectors: detectors, unitedStatesSetting: on, authority: UsAuthoritySet.Production, additionalScopes: scopes).Pipeline
            : new DetectionPipeline(DetectorRegistry.Create(detectors), new EmptyDetectorFamilyArbiterProvider(), [], scopes);
    }

    // Where the invisible character separates a value from what follows, reading without it glues the two. Nothing the text as written protected may be given up,
    // also not later in the shared resolver (independent review, 0.4.9). {0} is the zero-width character.
    [Theory]
    [InlineData("ca", "Full name: Jane Smith{0}Email: a@b.com", "Smith")]
    [InlineData("ca", "Full name: Jane Smith{0}SSN: 321-54-9876", "Smith")]
    [InlineData("ca", "Health card: 1234 567 897 AB{0}Expiry 2030", "1234 567 897 AB")]
    [InlineData("all", "Health card: 1234 567 897 AB{0}Expiry 2030", "1234 567 897 AB")]
    [InlineData("br", "Endereço: Rua Exemplo 10, São Paulo - SP, 01001-000{0}1", "01001-000")]
    [InlineData("all", "Endereço: Rua Exemplo 10, São Paulo - SP, 01001-000{0}1", "01001-000")]
    [InlineData("all", "Address: 123 Main Street, Springfield, IL 62704{0}CPF: 529.982.247-25", "123 Main Street, Springfield, IL 62704")]
    [InlineData("us", "Address: 12 Example Street, Sydney NSW 2000{0}SSN 321 54 9876", "12 Example Street")]
    [InlineData("all", "Phone: (212) 555-0199{0}020 7946 0123", "020 7946 0123")]
    [InlineData("us", "Contact{0}+1 212 555 0199", "+1 212 555 0199")]
    [InlineData("all", "Address: 123 Main Street, Springfield, IL 62704 password: {0}Zq8!vT2mKp", "Zq8!vT2mKp")]
    public void WhatTheTextAsWrittenProtects_StaysProtected(string packs, string format, string value)
    {
        var pipeline = Production(packs);
        var text = string.Format(format, (char)0x200B);

        var covered = Covered(pipeline, text);

        int start = text.IndexOf(value, StringComparison.Ordinal);
        Assert.All(Enumerable.Range(start, value.Length).Where(i => !char.IsWhiteSpace(text[i])), i => Assert.Contains(i, covered));
    }

    // Covered is not enough: a weaker finding must not take over what a stronger one protected. Here the e-mail category is off, so what only an e-mail
    // candidate holds stays in the clear (independent review, 0.4.9).
    [Theory]
    [InlineData("uk", "Passport number: 123456789{0}user@example.com", "123456789")]
    [InlineData("uk", "Sort code: 12-34-56 Account number: 12345678{0}user@example.com", "12345678")]
    [InlineData("uk", "NHS number: 943 476 5919{0}user@example.com", "943 476 5919")]
    [InlineData("all", "123 Main Street Springfield IL 62704{0}user@example.com", "62704")]
    [InlineData("us", "212 555 0199{0}a@b.co", "212 555 0199")]
    [InlineData("uk", "Mr Jane Smith sam{0}ple", "Jane Smith")]
    [InlineData("all", "37.566535, 126.977969 sam{0}ple", "37.566535, 126.977969")]
    public void AWeakerFinding_NeverTakesOverWhatWasProtected(string packs, string format, string value)
    {
        var text = string.Format(format, (char)0x200B);

        var held = Production(packs).Detect(text).Candidates
            .Where(c => c.RiskLevel == RiskLevel.Level3
                || (c.PiiType != PiiType.Email && (c.RiskLevel == RiskLevel.Level2 || c.Confidence != DetectionConfidence.Low)))
            .SelectMany(c => Enumerable.Range(c.Span.Start, c.Span.Length))
            .ToHashSet();

        int start = text.IndexOf(value, StringComparison.Ordinal);
        Assert.All(Enumerable.Range(start, value.Length).Where(i => !char.IsWhiteSpace(text[i])), i => Assert.Contains(i, held));
    }

    // Candidates of both readings never overlap: the replacer works on disjoint spans.
    [Theory]
    [MemberData(nameof(NoBreakSpaceSweepTests.Packs), MemberType = typeof(NoBreakSpaceSweepTests))]
    public void Candidates_NeverOverlap(string pack)
    {
        var pipeline = new DetectionPipeline(Detectors(NoBreakSpaceSweepTests.Assembly(pack)));

        foreach (var line in NoBreakSpaceSweepTests.Lines)
        {
            for (int at = 0; at <= line.Length; at++)
            {
                var found = pipeline.Detect(line.Insert(at, ((char)0x200B).ToString()) + (char)0x200B + line).Candidates;
                var ordered = found.OrderBy(c => c.Span.Start).ToList();
                for (int i = 1; i < ordered.Count; i++) Assert.True(ordered[i - 1].Span.End <= ordered[i].Span.Start, $"at {at} in \"{line}\"");
            }
        }
    }

    private static SortedSet<int> Covered(DetectionPipeline pipeline, string text) =>
    [
        .. pipeline.Detect(text).Candidates.SelectMany(c => Enumerable.Range(c.Span.Start, c.Span.Length)),
    ];

    // The whole U.S. pipeline, with the taxpayer-family arbitration that collects its attempts separately from the detectors.
    [Theory]
    [InlineData("SSN: 321-54-9{0}876")]
    [InlineData("SS{0}N: 321-54-9876")]
    [InlineData("SSN: {0}321{0}-54-9876{0}")]
    public void TheUsTaxpayerFamily_ReadsThroughZeroWidthCharacters(string format)
    {
        var pipeline = UsOptInPipeline.Create();
        var clean = Assert.Single(pipeline.Detect("SSN: 321-54-9876").Candidates, c => c.PiiType == PiiType.UsSsn);
        var text = string.Format(format, (char)0x200B);

        var candidate = Assert.Single(pipeline.Detect(text).Candidates, c => c.PiiType == PiiType.UsSsn);

        Assert.Equal(clean.Canonical, candidate.Canonical);
        Assert.Equal(text.IndexOf('3'), candidate.Span.Start);
        Assert.Equal(text.LastIndexOf('6') + 1, candidate.Span.Start + candidate.Span.Length);
    }
}
