namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.7, COMMON-WP01). One rule for every country pack where a value and an e-mail address overlap (the rule India, Brazil, Canada and Australia had):
//   * a LEVEL 3 value keeps its level and covers the WHOLE address, whatever the e-mail category, a trusted target or an exception says;
//   * a value below Level 3 that only PARTLY overlaps an address is protected whole, and the part of the address outside it follows the e-mail category (replaced when e-mail is on,
//     left when it is off) -- also where the part was taken by the value of ANOTHER country's pack;
//   * nothing else changes: the text outside the value and the address is the input's, and an address no value touches is the e-mail category's.
// Before 0.4.7 the U.S. and U.K. packs left the rest of the address ("SSN [SSN1]@mail.test") and two packs' values glued into one address left a host fragment ("@a.in.").
public sealed class CommonEmailCompletionTests
{
    private static string? Write(string[] packs, string text, bool emailOn = true) =>
        CommonWpRig.Write(CommonWpRig.Pipeline(packs), text, emailOn ? null : CommonWpRig.EmailOff);

    // ---------------------------------------------------------------------------------------------- Level 3 values of the U.S. and U.K. packs
    [Theory]
    [InlineData("SSN 123-45-6789@mail.test", "SSN [SSN1]")]
    [InlineData("SSN: 123-45-6789@mail.test", "SSN: [SSN1]")]
    [InlineData("mail a.b.123-45-6789@mail.test", "mail [SSN1]")]
    [InlineData("SSN 123-45-6789@mail.test, then call", "SSN [SSN1], then call")]
    [InlineData("a SSN 123-45-6789@mail.test.", "a SSN [SSN1].")]
    public void AUsSsnInsideAnAddress_CoversTheWholeAddress_WhateverTheEmailCategory(string text, string expected)
    {
        Assert.Equal(expected, Write(["us"], text));
        Assert.Equal(expected, Write(["us"], text, emailOn: false));
        Assert.Equal(expected, Write(["us", "jp", "uk", "br", "in", "ca", "au"], text));
    }

    [Theory]
    [InlineData("National Insurance number: AB 12 34 56 C.a@b.in", "National Insurance number: [NI-NUMBER1]")]
    [InlineData("National Insurance number: AB 12 34 56 C@mail.test", "National Insurance number: [NI-NUMBER1]")]
    public void AUkNationalInsuranceNumberInsideAnAddress_CoversTheWholeAddress_WhateverTheEmailCategory(string text, string expected)
    {
        Assert.Equal(expected, Write(["uk"], text));
        Assert.Equal(expected, Write(["uk"], text, emailOn: false));
        Assert.Equal(expected, Write(["us", "jp", "uk", "br", "in", "ca", "au"], text));
    }

    [Fact]
    public void AStructureOnlyNationalInsuranceNumberIsLevel2_SoTheRestOfTheAddressFollowsTheEmailCategory()
    {
        Assert.Equal("NI [NI-NUMBER1][이메일1]", Write(["uk"], "NI AB 12 34 56 C.a@b.in"));
        Assert.Equal("NI [NI-NUMBER1].a@b.in", Write(["uk"], "NI AB 12 34 56 C.a@b.in", emailOn: false));
    }

    [Fact]
    public void AnAddressNoValueTouches_IsStillTheEmailCategorys_AndTheValueBesideItIsUnchanged()
    {
        Assert.Equal("SSN [SSN1] and [이메일1]", Write(["us"], "SSN 123-45-6789 and bob@mail.test"));
        Assert.Equal("SSN [SSN1] and bob@mail.test", Write(["us"], "SSN 123-45-6789 and bob@mail.test", emailOn: false));
        Assert.Equal("mail [이메일1]", Write(["us", "uk"], "mail joao.silva@mail.test"));
        Assert.Null(Write(["us", "uk"], "mail joao.silva@mail.test", emailOn: false));
    }

    // ---------------------------------------------------------------------------------------------- two packs' values glued into one address
    [Fact]
    public void TheAddressValuesOfTwoPacksGluedIntoOneAddress_LeaveNoHostFragment_WhenEmailIsOn()
    {
        string[] packs = ["br", "in"];
        foreach (var text in new[]
                 {
                     "Rua das Flores, 123@a.in.",
                     "Flat 1, MG Road, Pune 411001@a.in.Rua das Flores, 123@a.in.",
                     "Flat 1, MG Road, Pune 411001@a.in.",
                 })
        {
            string written = Write(packs, text)!;
            Assert.DoesNotContain("@a.in", written, StringComparison.Ordinal);
            Assert.DoesNotContain("411001", written, StringComparison.Ordinal);
            Assert.DoesNotContain("Rua", written, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheAddressValuesOfTwoPacksGluedIntoOneAddress_FollowTheEmailCategory_WhenEmailIsOff()
    {
        // The values are protected whole; the rest of the address is the e-mail category's, and the category is off. (The policy of the published packs, unchanged.)
        Assert.Equal("[주소1]@a.in.[주소2]@a.in.", Write(["br", "in"], "Flat 1, MG Road, Pune 411001@a.in.Rua das Flores, 123@a.in.", emailOn: false));
        Assert.Equal("[주소1]@a.in.", Write(["br", "in"], "Rua das Flores, 123@a.in.", emailOn: false));
    }

    [Fact]
    public void WhereOnePackAlreadyCoveredTheRestOfTheAddress_NothingChanges()
    {
        Assert.Equal("[주소1][이메일1]", Write(["br"], "Rua das Flores, 123@mail.test"));
        Assert.Equal("[주소1]@mail.test", Write(["br"], "Rua das Flores, 123@mail.test", emailOn: false));
        Assert.Equal("CNPJ: [CNPJ1][이메일1]", Write(["br"], "CNPJ: 11.222.333/0001-81@mail.test"));
        Assert.Equal("TFN: [TFN1]", Write(["au"], "TFN: 123 456 782@mail.test"));
        Assert.Equal("TFN: [TFN1]", Write(["au"], "TFN: 123 456 782@mail.test", emailOn: false));
    }

    // ---------------------------------------------------------------------------------------------- D2: a U.S. or U.K. value that reaches into a longer address
    [Theory]
    [InlineData("uk", "Tel: 020 7946 0123@mail.test", "020 7946")]
    [InlineData("us", "Tel: (212) 555-1212@mail.test", "555-1212")]
    [InlineData("us,jp,uk,br,in,ca,au", "Tel: 020 7946 0123@mail.test", "020 7946")]
    public void AValueThatReachesIntoALongerAddress_IsProtectedWhole_WhateverTheEmailCategory(string packs, string text, string leftover)
    {
        foreach (bool emailOn in new[] { true, false })
        {
            string written = Write(packs.Split(','), text, emailOn)!;
            Assert.DoesNotContain(leftover, written, StringComparison.Ordinal);
            Assert.DoesNotContain("0123", written, StringComparison.Ordinal);
            Assert.StartsWith("Tel: ", written, StringComparison.Ordinal);
        }
    }
}
