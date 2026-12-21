namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.7, COMMON-WP01). A labelled name with a lower-case particle ("Jane van der Berg") is protected WHOLE in every pack combination that reads names, with
// Australia on or off. Before 0.4.7 only Australia read the compound particles; with it off the United Kingdom pack read "Jane" and (resolving by evidence before length) beat the U.S.
// pack that read the whole name, so "van der Berg" stayed in clear (the open item recorded with v0.4.6-beta).
public sealed class CommonNameProtectionTests
{
    public static TheoryData<string> Combinations() => new()
    {
        "us,jp,uk,br,in,ca", "us,uk,in,ca", "uk", "in", "ca", "us,uk", "us,in", "us,ca", "uk,in,ca", "us,jp,uk,br,in,ca,au",
    };

    [Theory, MemberData(nameof(Combinations))]
    public void ALabelledNameWithACompoundParticle_IsReplacedWhole_WhateverPacksAreOn(string packs)
    {
        var pipeline = CommonWpRig.Pipeline(packs.Split(','));
        Assert.Equal("Full name: [이름1]", CommonWpRig.Write(pipeline, "Full name: Jane van der Berg"));
        Assert.Equal("Full name: [이름1]", CommonWpRig.Write(pipeline, "Full name: Jan van den Berg"));
        Assert.Equal("Full name: [이름1]", CommonWpRig.Write(pipeline, "Full name: Hans von dem Busche"));
        Assert.Equal("Full name: [이름1]. Thanks!", CommonWpRig.Write(pipeline, "Full name: Jane van der Berg. Thanks!"));
    }

    [Theory, MemberData(nameof(Combinations))]
    public void ASurnameThatStartsWithAParticle_IsReplacedWhole_WhateverPacksAreOn(string packs)
    {
        var pipeline = CommonWpRig.Pipeline(packs.Split(','));
        Assert.Equal("Surname: [이름1]", CommonWpRig.Write(pipeline, "Surname: van der Berg"));
        Assert.Equal("Last name: [이름1]. Thanks!", CommonWpRig.Write(pipeline, "Last name: de la Cruz. Thanks!"));
    }

    [Theory, MemberData(nameof(Combinations))]
    public void TheSurroundingSentenceAndTheOtherBoundaries_AreKept(string packs)
    {
        var pipeline = CommonWpRig.Pipeline(packs.Split(','));
        Assert.Equal("Full name: [이름1]. Thanks!", CommonWpRig.Write(pipeline, "Full name: Jane Citizen. Thanks!"));
        // A particle that no capitalised word follows is not part of the name; a lower-case surname is not read by the capitalised-word packs.
        Assert.DoesNotContain("Jane", CommonWpRig.Write(pipeline, "Full name: Jane der")!, StringComparison.Ordinal);
    }
}

// Review (Opus, COMMON-WP01): the name must not run into the National Insurance number written after it.
public sealed class CommonNameBeforeNationalInsuranceTests
{
    [Theory]
    [InlineData("uk")]
    [InlineData("us,jp,uk,br,in,ca")]
    [InlineData("us,jp,uk,br,in,ca,au")]
    public void ANameWithParticlesFollowedByANationalInsuranceNumber_LeavesNeitherInClear(string packs)
    {
        string written = CommonWpRig.Write(CommonWpRig.Pipeline(packs.Split(',')), "Full name: Jane van der Berg NI AB 12 34 56 C")!;
        Assert.DoesNotContain("12 34 56", written, StringComparison.Ordinal);
        Assert.DoesNotContain("Berg", written, StringComparison.Ordinal);
    }
}
