using Privon.App;
using Privon.AuProductIntegration;
using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// PRIVON 0.4.6 (AU-WP01). What the real ClipboardPrivacyProcessor does with Australian values: the expected results of docs/au-pack.md ("Expected results"), written before the code,
// with Australia alone on and with all seven packs on. The choice and activation sources are fakes: no store, key, clipboard or window is used. SYNTHETIC values only.
public sealed class AuProtectionPolicyTests
{
    private sealed class On : ICountrySettingSource, IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource, IAuActivationSource
    {
        public CountryChoiceState Activation = CountryChoiceState.On;
        CountrySettingObservation ICountrySettingSource.Read() => CountrySettingObservation.AuthenticatedOn;
        CountryChoiceState IUsActivationSource.Read() => Activation;
        CountryChoiceState IJpActivationSource.Read() => Activation;
        CountryChoiceState IUkActivationSource.Read() => Activation;
        CountryChoiceState IBrActivationSource.Read() => Activation;
        CountryChoiceState IInActivationSource.Read() => Activation;
        CountryChoiceState ICaActivationSource.Read() => Activation;
        CountryChoiceState IAuActivationSource.Read() => Activation;
    }

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    // Only Australia is activated; every other pack is off (a Missing activation), so the expected results are Australia's own.
    private static DetectionPipeline AustraliaOnly()
    {
        var off = new On { Activation = CountryChoiceState.Missing };
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, off, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, off);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, off);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, off);
        var india = InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, off);
        var canada = CaGatedOptInOwner.Create(us, jp, uk, br, india, on, on, on, on, on, on, off);
        return AuGatedOptInOwner.Create(us, jp, uk, br, india, canada, on, on, on, on, on, on, on, on).CurrentPipeline();
    }

    private static DetectionPipeline AllSevenOn()
    {
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, on, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, on);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, on);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, on);
        var india = InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, on);
        var canada = CaGatedOptInOwner.Create(us, jp, uk, br, india, on, on, on, on, on, on, on);
        return AuGatedOptInOwner.Create(us, jp, uk, br, india, canada, on, on, on, on, on, on, on, on).CurrentPipeline();
    }

    private static ClipboardPrivacyProcessingOutcome Process(DetectionPipeline pipeline, string text) =>
        new ClipboardPrivacyProcessor(
                () => pipeline, new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(ProtectionCategorySettings.AllOn), new FakeUserExceptionProvider([]))
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text));

    private static string? Replaced(DetectionPipeline p, string text) => Process(p, text).WritePlan is ClipboardWritePlan w ? w.ReplacementText : null;

    public static TheoryData<string, string> Normal() => new()
    {
        { "TFN: 123 456 782", "TFN: [TFN1]" },
        { "Tax file number 123456782", "Tax file number [TFN1]" },
        { "TFN 12345678", "TFN [TFN1]" },
        { "Medicare: 2123 45670 1", "Medicare: [AU-MEDICARE1]" },
        { "Medicare card number 2123456701 / 2", "Medicare card number [AU-MEDICARE1]" },
        { "Passport: N1234567", "Passport: [AU-PASSPORT1]" },
        { "Australian passport PA1234567", "Australian passport [AU-PASSPORT1]" },
        { "Driver licence: 12345678", "Driver licence: [AU-LICENCE1]" },
        { "DL: AB123456", "DL: [AU-LICENCE1]" },
        { "Account number: 12345678", "Account number: [계좌1]" },
        { "BSB 062-001 Account number: 12345678", "BSB 062-001 Account number: [계좌1]" },
        { "Mobile: 0412 345 678", "Mobile: [전화번호1]" },
        { "Call +61 412 345 678 today", "Call [전화번호1] today" },
        { "Tel: (02) 9876 5432", "Tel: [전화번호1]" },
        { "Phone 02 9876 5432", "Phone [전화번호1]" },
        { "+61 2 9876 5432", "[전화번호1]" },
        { "45 George St, Sydney NSW 2000", "[주소1]" },
        { "Unit 2, 17 Jones St, Hobart TAS 7000", "[주소1]" },
        { "2/17 Jones St, Perth WA 6000", "[주소1]" },
        { "PO Box 87, Darwin NT 0800", "[주소1]" },
        { "Full name: Jane Citizen", "Full name: [이름1]" },
    };

    public static TheoryData<string, string> Adjacent() => new()
    {
        { "On 12 March, 45 George St, Sydney NSW 2000 Thanks!", "On 12 March, [주소1] Thanks!" },
        { "Qty 5 items, 45 George St, Sydney NSW 2000", "Qty 5 items, [주소1]" },
        { "Order 66 shipped 45 George St, Sydney NSW 2000", "Order 66 shipped [주소1]" },
        { "On 12 March street fair at 45 George St, Sydney NSW 2000", "On 12 March street fair at [주소1]" },
        { "TFN: 123 456 782 12 March", "TFN: [TFN1] 12 March" },
        { "Medicare: 2123 45670 1 12 March", "Medicare: [AU-MEDICARE1] 12 March" },
        { "Account number: 1234 5678 12 hours", "Account number: [계좌1] hours" },
        { "Full name: Jane Citizen. Thanks", "Full name: [이름1]. Thanks" },
        { "Passport: N1234567 expires 2030", "Passport: [AU-PASSPORT1] expires 2030" },
        { "Hello team, Licence number: 2024123100 Thanks!", "Hello team, Licence number: [AU-LICENCE1] Thanks!" },
        { "Hello team, Full name: Jane Citizen. Thanks!", "Hello team, Full name: [이름1]. Thanks!" },
        { "Hello team, Full name: Rahul Sharma. Thanks!", "Hello team, Full name: [이름1]. Thanks!" },
    };

    [Theory]
    [MemberData(nameof(Normal))]
    [MemberData(nameof(Adjacent))]
    public void AustraliaAlone_GivesTheExpectedReplacement(string text, string expected) => Assert.Equal(expected, Replaced(AustraliaOnly(), text));

    [Theory]
    [MemberData(nameof(Normal))]
    [MemberData(nameof(Adjacent))]
    public void WithEveryPackOn_TheSameTextGivesTheSameReplacement_OrTheOriginalIsStillCovered(string text, string expected)
    {
        string? replaced = Replaced(AllSevenOn(), text);
        Assert.NotNull(replaced);
        if (!expected.Contains("[AU-", StringComparison.Ordinal))
        {
            Assert.Equal(expected, replaced);
            return;
        }

        // A passport or licence shape is also read by other packs, and the lower rank wins (docs/au-pack.md, cross-pack table): the stem may be another pack's, the original is
        // covered either way and the text around it is kept character for character.
        string Mask(string t) => System.Text.RegularExpressions.Regex.Replace(t, @"\[[A-Z]+(?:-[A-Z]+)?[0-9]+\]", "[X]");
        Assert.Equal(Mask(expected), Mask(replaced));
    }

    [Theory]
    [InlineData("ref 123 456 782 end")]
    [InlineData("ref 2123 45670 1 end")]
    [InlineData("Postcode: 2000")]
    [InlineData("Dr Jane Citizen")]
    [InlineData("NSW 2000")]
    public void AQuestionIsOnlyAskedAbout_NothingIsRewrittenBeforeTheDecision(string text)
    {
        var outcome = Process(AustraliaOnly(), text);

        Assert.Null(outcome.WritePlan);
        var item = Assert.Single(outcome.DecisionPlan!.Items);
        Assert.Equal(RiskLevel.Level1, item.RiskLevel);
    }

    [Theory]
    [InlineData("1800 123 456")]
    [InlineData("13 12 34")]
    [InlineData("ABN 51 824 753 556")]
    [InlineData("BSB 062-001")]
    [InlineData("ACN 004 085 616")]
    [InlineData("TFN-looking ref 123456782")]
    [InlineData("NSW 3000")]
    [InlineData("Order 123456789 shipped on 2026-12-18 at 14:30 for $1,234.56")]
    [InlineData("Invoice 416 total 125000")]
    public void WhatIsNotReadIsLeftUnchanged_AndNothingIsAsked(string text)
    {
        var outcome = Process(AustraliaOnly(), text);

        Assert.Null(outcome.WritePlan);
        Assert.Null(outcome.DecisionPlan);
    }

    [Fact]
    public void ALabelledValueBesideAQuestion_ProtectsBothAtOnce()
    {
        string? replaced = Replaced(AustraliaOnly(), "TFN: 123 456 782 and ref 2123 45670 1 and Postcode: 2000");

        Assert.NotNull(replaced);
        Assert.DoesNotContain("123 456 782", replaced, StringComparison.Ordinal);
        Assert.DoesNotContain("2123 45670 1", replaced, StringComparison.Ordinal);
    }

    [Fact]
    public void ANumberThatPassesBothTheSinAndTheTfnCheck_IsOneQuestionWithEveryPackOn_AndNothingIsRewritten()
    {
        var outcome = Process(AllSevenOn(), "ref 123 456 782 end");

        Assert.Null(outcome.WritePlan);
        Assert.Single(outcome.DecisionPlan!.Items);
    }

    [Theory]
    [InlineData("Tel: 020 7946 0123")]                           // UK London
    [InlineData("Tel: (416) 555-0199")]                          // Canada
    public void AnotherCountrysNumber_IsNotAnAustralianPhone_ButIsStillProtectedByItsOwnPackWhenOn(string text)
    {
        Assert.Null(Replaced(AustraliaOnly(), text));
        Assert.Equal("Tel: [전화번호1]", Replaced(AllSevenOn(), text));
    }

    [Fact]
    public void TheCanadaBoundaryResultsAreTheSameWithAustraliaOn()
    {
        var all = AllSevenOn();

        Assert.Equal("Hello team, On 12 March, [주소1] Thanks!", Replaced(all, "Hello team, On 12 March, 123 Main St, Toronto ON M5V 2T6 Thanks!"));
        Assert.Equal("Hello team, Health card number [CA-HEALTH1] ON file Thanks!", Replaced(all, "Hello team, Health card number 1234567890 ON file Thanks!"));
        Assert.Equal("Hello team, Driver's licence: [CA-LICENCE1] 12 March Thanks!", Replaced(all, "Hello team, Driver's licence: A1234-56789-01234 12 March Thanks!"));
        Assert.Equal("Hello team, Full name: [이름1]. Thanks!", Replaced(all, "Hello team, Full name: Marie Tremblay. Thanks!"));

        // AU-WP01 review (Opus) important 1: a French day or count after a labelled number stays outside the value with Australia on, exactly as with Canada alone.
        Assert.Equal("Account no: [계좌1] 12 pièces", Replaced(all, "Account no: 12345-678 12 pièces"));
        Assert.Equal("Account no: [계좌1] 12 mars", Replaced(all, "Account no: 12345-678 12 mars"));
        Assert.Equal("Driver licence: [CA-LICENCE1] 12 mars", Replaced(all, "Driver licence: 12-345-678 12 mars"));

        Assert.Equal("Hello team, Name: Mohd. Rafi Thanks!", Replaced(all, "Hello team, Name: Mohd. Rafi Thanks!") ?? "Hello team, Name: Mohd. Rafi Thanks!");   // a bare Name label is a question (nothing rewritten)
    }
}
