using Privon.Detection;
using Privon.AuProductIntegration;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.7 (COMMON-WP01), name detection in common. A labelled name keeps the lower-case particles inside it (van der, van den, van de, von der, von dem, der, den, de la, de, du, des, la,
// le, van, von, di, da) in EVERY pack that reads names, the way the Australian pack (0.4.6) reads them. Before, this pack read "Jane" of "Full name: Jane van der Berg" and left "van der Berg".
// SYNTHETIC values only. The boundaries (the label, the separator, the stop words, the sentence end, the initials) are the pack's own and unchanged.
public sealed class AuNameParticleTests
{
    private static List<string> Names(string text) =>
        AuIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text))))
            .Where(c => c.DetectorId!.Value == "au.name").OrderBy(c => c.Span.Start).Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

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
