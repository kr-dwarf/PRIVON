using Privon.Core;
using Privon.Detection;

namespace Privon.AuProductIntegration.Tests;

// PRIVON 0.4.9 -- a labelled name must stop before the "NI" / "NINO" of a National Insurance number also when the blank after it is a no-break space (text copied
// from a web page), so the number is not swallowed by the name and left partly in the clear. The number below is a synthetic NIM39110-shaped value.
public class NationalInsuranceAfterANameTests
{
    private static readonly IDetector[] NameDetectors =
    [
        new AuNameCandidateDetector(),
        new Privon.CaProductIntegration.CaNameCandidateDetector(),
        new Privon.InProductIntegration.InNameCandidateDetector(),
        new Privon.UkProductIntegration.UkNameCandidateDetector(),
    ];

    [Theory]
    [InlineData("Full name: Jane Smith NI\u00A0AB 12 34 56 C")]
    [InlineData("Full name: Jane Smith NI\u00A0AB\u00A012\u00A034\u00A056\u00A0C")]
    [InlineData("Full name: Jane Smith NI\u00A0: AB 12 34 56 C")]
    [InlineData("Full name: Jane Smith NINO\u00A0AB 12 34 56 C")]
    [InlineData("Full name: Jane Smith NI\u202FAB 12 34 56 C")]
    [InlineData("Full name: Jane Smith NI AB 12 34 56 C")]
    public void TheNameEndsBeforeTheNationalInsuranceLabel(string text)
    {
        var names = NameDetectors.SelectMany(detector => new DetectionPipeline([detector]).Detect(text).Candidates).ToList();

        Assert.NotEmpty(names);
        Assert.All(names, name => Assert.Equal("Jane Smith", text.Substring(name.Span.Start, name.Span.Length)));
    }

    [Theory]
    [InlineData("Full name: Wei\u00A0Ni", "Wei\u00A0Ni")]
    [InlineData("Full name: Ni\u00A0Wei", "Ni\u00A0Wei")]
    public void AnActualNameWithThoseLetters_IsStillAName(string text, string expected)
    {
        var names = new DetectionPipeline([new AuNameCandidateDetector()]).Detect(text).Candidates.ToList();

        Assert.Equal(expected, text.Substring(names.Single().Span.Start, names.Single().Span.Length));
    }
}

// PRIVON 0.4.9 -- a no-break space between the words of a labelled name must not leave the surname in the clear.
public class NoBreakSpaceInALabelledNameTests
{
    public static TheoryData<string> Packs() => new() { "au", "ca", "in", "uk", "br", "us" };

    private static IDetector Detector(string pack) => pack switch
    {
        "au" => new AuNameCandidateDetector(),
        "ca" => new Privon.CaProductIntegration.CaNameCandidateDetector(),
        "in" => new Privon.InProductIntegration.InNameCandidateDetector(),
        "uk" => new Privon.UkProductIntegration.UkNameCandidateDetector(),
        "br" => new Privon.BrProductIntegration.BrNameCandidateDetector(),
        _ => (IDetector)Activator.CreateInstance(
            (pack == "us" ? typeof(Privon.UsProductIntegration.UsOptInPipeline) : typeof(Privon.JpProductIntegration.JpOptInGate)).Assembly
                .GetTypes().Single(type => !type.IsAbstract && type.Name.EndsWith("NameCandidateDetector", StringComparison.Ordinal)))!,
    };

    [Theory]
    [MemberData(nameof(Packs))]
    public void TheWholeNameIsRead(string pack)
    {
        const string text = "Full name: Jane\u00A0Smith";
        var withSpace = new DetectionPipeline([Detector(pack)]).Detect("Full name: Jane Smith").Candidates.Count;
        if (withSpace == 0) return; // this pack does not read this label at all: not a no-break-space matter

        var names = new DetectionPipeline([Detector(pack)]).Detect(text).Candidates.ToList();

        Assert.Equal("Jane\u00A0Smith", text.Substring(names.Single().Span.Start, names.Single().Span.Length));
    }
}
