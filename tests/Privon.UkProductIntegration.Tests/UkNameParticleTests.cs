using Privon.Detection;
using Privon.UkProductIntegration;

namespace Privon.UkProductIntegration.Tests;

// PRIVON 0.4.7 (COMMON-WP01), name detection in common. A labelled name keeps the lower-case particles inside it (van der, van den, van de, von der, von dem, der, den, de la, de, du, des, la,
// le, van, von, di, da) in EVERY pack that reads names, the way the Australian pack (0.4.6) reads them. Before, this pack read "Jane" of "Full name: Jane van der Berg" and left "van der Berg".
// SYNTHETIC values only. The boundaries (the label, the separator, the stop words, the sentence end, the initials) are the pack's own and unchanged.
public sealed class UkNameParticleTests
{
    private static List<string> Names(string text) =>
        UkIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text))))
            .Where(c => c.DetectorId!.Value == "uk.name").OrderBy(c => c.Span.Start).Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    [Theory]
    [InlineData("Full name: Jane van der Berg", "Jane van der Berg")]
    [InlineData("Full name: Jan van den Berg", "Jan van den Berg")]
    [InlineData("Full name: Jane van de Berg", "Jane van de Berg")]
    [InlineData("Full name: Jane von der Heide", "Jane von der Heide")]
    [InlineData("Full name: Hans von dem Busche", "Hans von dem Busche")]
    [InlineData("Full name: Maria de la Cruz", "Maria de la Cruz")]
    [InlineData("Full name: Ludwig von Beethoven", "Ludwig von Beethoven")]
    [InlineData("Full name: Jane van der Berg. Thanks!", "Jane van der Berg")]
    [InlineData("Name: Jane van der Berg", "Jane van der Berg")]
    [InlineData("Mr Hans von der Heide", "Hans von der Heide")]
    [InlineData("Full name: Jane van der Berg\nTel: 555", "Jane van der Berg")]
    [InlineData("Full name: Jane Citizen. Thanks!", "Jane Citizen")]
    public void ALabelledNameKeepsTheParticlesInsideIt(string text, string name) => Assert.Equal([name], Names(text));

    [Theory]
    [InlineData("Full name: Jane der", "Jane")]
    [InlineData("Full name: Jane van der berg", "Jane")]
    [InlineData("Full name: Jane van der", "Jane")]
    [InlineData("Full name: Jane van der Address: 5 Main St", "Jane")]
    public void AParticleNoCapitalisedWordFollowsIsNotPartOfTheName(string text, string name) => Assert.Equal([name], Names(text));
}

// Review (Opus, COMMON-WP01): a name that now runs through its particles must still end before the label of the next field. "NI" (National Insurance) is such a label: without it the name
// read "Jane van der Berg NI AB" and beat the NINO that follows, leaving its digits in clear.
public sealed class UkNameBeforeNationalInsuranceTests
{
    private static List<DetectionCandidate> Run(string text) =>
        UkIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text)))).ToList();

    [Theory]
    [InlineData("Full name: Jane van der Berg NI AB 12 34 56 C", "Jane van der Berg", "AB 12 34 56 C")]
    [InlineData("Full name: Jane Berg NI AB 12 34 56 C", "Jane Berg", "AB 12 34 56 C")]
    [InlineData("Full name: Jane van der Berg NINO AB 12 34 56 C", "Jane van der Berg", "AB 12 34 56 C")]
    public void ANameEndsBeforeTheNiLabelOfTheNextField_SoTheNationalInsuranceNumberIsStillRead(string text, string name, string nino)
    {
        var found = Run(text);
        Assert.Equal(name, text.Substring(found.Single(c => c.DetectorId!.Value == "uk.name").Span.Start, found.Single(c => c.DetectorId!.Value == "uk.name").Span.Length));
        var n = found.Single(c => c.DetectorId!.Value == "uk.nino");
        Assert.Equal(nino, text.Substring(n.Span.Start, n.Span.Length));
    }
}
