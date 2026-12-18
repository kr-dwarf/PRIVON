using Privon.Core;
using Privon.Detection;
using Privon.InProductIntegration;

namespace Privon.InProductIntegration.Tests;

// PRIVON 0.4.5 fix (QA ca2, case D10): with every country pack on, "Full name: Marie Tremblay. Thanks!" lost ". Thanks" because the India name token took the sentence that follows the name,
// and the shared resolver (equal level and evidence) kept the longer span. This is a defect of the India name reading itself (it also exists with India alone, v0.4.4-beta): the contract
// fixed for the UK pack says a replaced span is the value and nothing else. SYNTHETIC values only.
public sealed class InBoundaryTests
{
    private static List<string> Found(string text, string detectorId) =>
        InIntegrationCandidates.CreateDetectors().SelectMany(d => d.Detect(new DetectionContext(NormalizedView.Build(text))))
            .Where(c => c.DetectorId!.Value == detectorId).OrderBy(c => c.Span.Start).Select(c => text.Substring(c.Span.Start, c.Span.Length)).ToList();

    [Theory]
    [InlineData("Full Name: Rahul Sharma. Thanks", "Rahul Sharma")]
    [InlineData("Full Name: Rahul Sharma. Please call", "Rahul Sharma")]
    [InlineData("Mr. Rahul Sharma. Thanks", "Rahul Sharma")]
    [InlineData("Full Name: Rahul Sharma.", "Rahul Sharma")]
    [InlineData("Name: Priya Nair. Regards", "Priya Nair")]
    public void ANameEndsBeforeTheSentenceThatFollowsIt(string text, string name) => Assert.Equal([name], Found(text, "in.name"));

    [Theory]
    [InlineData("Full Name: R. K. Sharma", "R. K. Sharma")]
    [InlineData("Full Name: R.K. Sharma", "R.K. Sharma")]
    [InlineData("Full Name: Rahul Sharma Jr. thanks", "Rahul Sharma Jr.")]
    [InlineData("Full Name: Dr. Rahul Sharma", "Dr. Rahul Sharma")]
    [InlineData("Full Name: E\u0301. Sharma", "E\u0301. Sharma")]
    public void InitialsAndShortAbbreviationsStayPartOfTheName(string text, string name) => Assert.Equal([name], Found(text, "in.name"));
}
