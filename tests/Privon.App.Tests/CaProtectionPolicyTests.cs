using Privon.App;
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

// SYNTHETIC DATA ONLY (PRIVON 0.4.5, CA-WP01). What the real ClipboardPrivacyProcessor does with Canadian values: a SIN written in groups of three with no label (Level 1: a
// question), alone and next to values protected automatically; a Level 3 value in or at an e-mail address; a Level 2 value that partly overlaps one. The choice and activation
// sources are fakes: no store, key, clipboard or window is used. Expected results come from docs/ca-pack.md.
public sealed class CaProtectionPolicyTests
{
    private sealed class On : ICountrySettingSource, IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource
    {
        public CountryChoiceState Activation = CountryChoiceState.On;
        CountrySettingObservation ICountrySettingSource.Read() => CountrySettingObservation.AuthenticatedOn;
        CountryChoiceState IUsActivationSource.Read() => Activation;
        CountryChoiceState IJpActivationSource.Read() => Activation;
        CountryChoiceState IUkActivationSource.Read() => Activation;
        CountryChoiceState IBrActivationSource.Read() => Activation;
        CountryChoiceState IInActivationSource.Read() => Activation;
        CountryChoiceState ICaActivationSource.Read() => Activation;
    }

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    // Only Canada is activated; every other pack is off (a Missing activation), so the expected results are Canada's own.
    private static DetectionPipeline CanadaPipeline()
    {
        var off = new On { Activation = CountryChoiceState.Missing };
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, off, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, off);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, off);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, off);
        var india = InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, off);
        return CaGatedOptInOwner.Create(us, jp, uk, br, india, on, on, on, on, on, on, on).CurrentPipeline();
    }

    private static ClipboardPrivacyProcessingOutcome Process(
        string text, ProtectionCategorySettings? categories = null, TrustExceptionSnapshot? trust = null, IReadOnlyList<UserExceptionValue>? exceptions = null)
    {
        var pipeline = CanadaPipeline();
        return new ClipboardPrivacyProcessor(
                () => pipeline,
                trust is null ? new FakeTrustExceptionProvider() : new FakeTrustExceptionProvider(trust),
                new FakeProtectionCategorySettingsProvider(categories ?? ProtectionCategorySettings.AllOn),
                new FakeUserExceptionProvider(exceptions ?? []))
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text));
    }

    private static readonly ProtectionCategorySettings AllCategoriesOff = new(false, false, false, false, false);

    [Fact]
    public void AGroupedSinAlone_IsAsked_AndNothingIsRewrittenBeforeTheDecision()
    {
        var outcome = Process("ref 123 456 782");

        Assert.Null(outcome.WritePlan);
        var item = Assert.Single(outcome.DecisionPlan!.Items);
        Assert.Equal(RiskLevel.Level1, item.RiskLevel);
    }

    [Fact]
    public void TheSameGroupedSinTwice_IsOneQuestion()
    {
        var outcome = Process("123 456 782 confirmed: 123 456 782");

        Assert.Single(outcome.DecisionPlan!.Items);
    }

    [Fact]
    public void ALabelledAndAnUnlabelledOccurrenceOfOneSin_AreProtectedTogether_WithOnePlaceholderAndOneItem()
    {
        var outcome = Process("SIN: 123 456 782 ref 123456782");

        Assert.Equal("SIN: [SIN1] ref [SIN1]", outcome.WritePlan!.ReplacementText);
        Assert.Equal(RiskLevel.Level3, Assert.Single(outcome.DecisionPlan!.Items).RiskLevel);
    }

    // The existing O-3 rule: when the copy holds a Level 3 value, the values that would be asked about are protected with it at once.
    [Fact]
    public void WithAnotherLevel3Value_TheGroupedSinAndThePostalCodeAreProtectedAtOnce()
    {
        var outcome = Process("Passport: AB123456 ref 123 456 782 on 2026-12-18 for $1,234 near M5V 2T6");

        Assert.Equal("Passport: [CA-PASSPORT1] ref [SIN1] on 2026-12-18 for $1,234 near [주소1]", outcome.WritePlan!.ReplacementText);
    }

    // The existing Level 1 rule, unchanged: without a Level 3 value, a pending question means nothing is rewritten yet -- including a value that alone would be protected at once.
    [Fact]
    public void WithOnlyALevel2Value_TheCopyWaitsForTheDecision()
    {
        var outcome = Process("Tel: +1 416 555 0199 ref 123 456 782");

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
        Assert.Contains(outcome.DecisionPlan!.Items, i => i.RiskLevel == RiskLevel.Level1);
    }

    [Fact]
    public void AKoreanResidentNumberNextToAGroupedSin_ProtectsBothAtOnce()
    {
        var outcome = Process("901231-1234567 ref 123 456 782");

        string replaced = outcome.WritePlan!.ReplacementText;
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);
        Assert.DoesNotContain("123 456 782", replaced, StringComparison.Ordinal);
    }

    [Fact]
    public void APostalCodeLabelAlone_IsAQuestion_AndAnAddressWithAPostalCode_IsProtectedAtOnce()
    {
        Assert.Null(Process("Postal code: M5V 2T6").WritePlan);
        var address = Process("Ship to 123 Main St, Toronto ON M5V 2T6 today");
        Assert.Equal("Ship to [주소1] today", address.WritePlan!.ReplacementText);
        var french = Process("Livrer à 12 Rue Principale, Rimouski (Québec) G5L 1A1 demain");
        Assert.Equal("Livrer à [주소1] demain", french.WritePlan!.ReplacementText);
    }

    [Fact]
    public void ACanadianPhone_IsProtectedAtOnce_AndAnAmericanOneIsLeftToTheUsPack()
    {
        Assert.Equal("Call [전화번호1] now", Process("Call (416) 555-0199 now").WritePlan!.ReplacementText);
        Assert.Equal("Call [전화번호1] now", Process("Call +1 514-555-0199 ext. 12 now").WritePlan!.ReplacementText);
        Assert.Null(Process("Call (212) 555-0199 now").WritePlan);                      // a U.S. area code: the U.S. pack is off here
    }

    [Fact]
    public void AMaskedOrPlaceholderSin_IsLeftAlone()
    {
        Assert.Null(Process("ref 000 000 000 end").WritePlan);
        Assert.Null(Process("ref 123 456 78X end").WritePlan);
    }

    [Fact]
    public void Dates_Times_Amounts_AndCounts_AreLeftAlone()
    {
        var outcome = Process("Meeting 2026-12-18 at 10:30, total $1,234.56, 12 items, order #123456789, ref 4165550199.");

        Assert.Null(outcome.WritePlan);
        Assert.Null(outcome.DecisionPlan);
    }

    // ---------------------------------------------------------------------------------------------------------------- Canada value inside an address
    // A LEVEL 3 Canada value that overlaps an address the Global detector reports keeps Level 3 and covers the whole address (the same approved policy as India and Brazil). The
    // address is replaced with the Canada placeholder of the value; the e-mail category, a trusted target and a user exception do not weaken it; and the copy still counts as
    // holding a Level 3 value, so a Level 1 value elsewhere in it is protected at once (O-3).

    [Fact]
    public void AnAddressHoldingALevel3CanadaValue_IsReplacedWholeWithTheCanadaPlaceholder()
    {
        Assert.Equal("Passport: [CA-PASSPORT1]", Process("Passport: AB123456@mail.ca").WritePlan!.ReplacementText);
        Assert.Equal("SIN: [SIN1]", Process("SIN: 123 456 782@mail.ca").WritePlan!.ReplacementText);
        Assert.Equal("Account number: [계좌1]", Process("Account number: 1234567@bank.ca").WritePlan!.ReplacementText);
        Assert.Equal("OHIP: [CA-HEALTH1]", Process("OHIP: 1234567890@mail.ca").WritePlan!.ReplacementText);
    }

    [Fact]
    public void AnAddressHoldingALevel3CanadaValue_IsStillProtected_WhenTheEmailCategoryIsOff_OrEveryCategoryIsOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn with { EmailEnabled = false }, AllCategoriesOff })
        {
            Assert.Equal("Passport: [CA-PASSPORT1]", Process("Passport: AB123456@mail.ca", categories).WritePlan!.ReplacementText);
            Assert.Equal("SIN: [SIN1]", Process("SIN: 123 456 782@mail.ca", categories).WritePlan!.ReplacementText);
        }

        // a plain address (no Canada value inside) is the e-mail category's: switched off, it stays as it is
        Assert.Null(Process("write marie@mail.ca", ProtectionCategorySettings.AllOn with { EmailEnabled = false }).WritePlan);
    }

    [Fact]
    public void AnAddressHoldingALevel3CanadaValue_IsStillProtected_WhenTheAddressIsTrustedOrAnException()
    {
        var email = DetectionPipeline.CreateDefault().Detect("Passport: AB123456@mail.ca").Candidates.Single(c => c.PiiType == PiiType.Email).Canonical!.Value;
        var trust = new TrustExceptionSnapshot(trustedPublic: [new TrustedPublicValue(email.PiiType, email)], exceptions: [new AmbiguousExceptionValue(email.PiiType, email)]);

        Assert.Equal("Passport: [CA-PASSPORT1]", Process("Passport: AB123456@mail.ca", trust: trust).WritePlan!.ReplacementText);
        Assert.Equal("Passport: [CA-PASSPORT1]", Process("Passport: AB123456@mail.ca", exceptions: [new UserExceptionValue(email.PiiType, email)]).WritePlan!.ReplacementText);
    }

    [Fact]
    public void AnAddressHoldingALevel3CanadaValue_NextToALevel1Value_ProtectsTheWholeCopyAtOnce()
    {
        var outcome = Process("Passport: AB123456@mail.ca and Postal code: M5V 2T6");

        Assert.Equal("Passport: [CA-PASSPORT1] and Postal code: [주소1]", outcome.WritePlan!.ReplacementText);
        Assert.DoesNotContain("AB123456", outcome.WritePlan.ReplacementText, StringComparison.Ordinal);
    }

    [Fact]
    public void ALevel2ValueInsideAnAddress_IsLeftToTheAddress_AndKeepsTheEmailCategory()
    {
        Assert.Equal("mail [이메일1]", Process("mail marie.416-555-0199@mail.ca").WritePlan!.ReplacementText);
        Assert.Null(Process("mail marie.416-555-0199@mail.ca", ProtectionCategorySettings.AllOn with { EmailEnabled = false }).WritePlan);
    }

    // A value below Level 3 that only PARTLY overlaps an address: the e-mail setting must not cut the protected range of the value -- no part of the value is left in clear with
    // e-mail off.
    [Fact]
    public void APhoneThatPartlyOverlapsAnAddress_IsNotLeftHalfInClear_WithTheEmailCategoryOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn, ProtectionCategorySettings.AllOn with { EmailEnabled = false } })
        {
            string replaced = Process("Tel: +1 416 555 0199@mail.ca", categories).WritePlan!.ReplacementText;
            Assert.DoesNotContain("416", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("555", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("0199", replaced, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ANameThatPartlyOverlapsAnAddress_IsNotLeftHalfInClear_WithTheEmailCategoryOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn, ProtectionCategorySettings.AllOn with { EmailEnabled = false } })
        {
            string replaced = Process("Full name: Marie Tremblay.mt@mail.ca", categories).WritePlan!.ReplacementText;
            Assert.DoesNotContain("Marie", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("Tremblay", replaced, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnAddressThatPartlyOverlapsAPostalCodeAddress_IsNotLeftHalfInClear_WithTheEmailCategoryOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn, ProtectionCategorySettings.AllOn with { EmailEnabled = false } })
        {
            string replaced = Process("Ship to 123 Main St, Toronto ON M5V 2T6@mail.ca", categories).WritePlan!.ReplacementText;
            Assert.DoesNotContain("123 Main", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("M5V", replaced, StringComparison.Ordinal);
        }
    }

    // ---- adjacent information (the contract fixed for the UK pack): the rewritten text keeps the date, count, time, order number and sentence next to a value ----

    [Theory]
    [InlineData("Hello team, On 12 March, 123 Main St, Toronto ON M5V 2T6 Thanks!", "Hello team, On 12 March, [주소1] Thanks!")]
    [InlineData("Hello team, Qty 5 items, 123 Main St, Toronto ON M5V 2T6 Thanks!", "Hello team, Qty 5 items, [주소1] Thanks!")]
    [InlineData("Hello team, Order 66 shipped 123 Main St, Toronto ON M5V 2T6 Thanks!", "Hello team, Order 66 shipped [주소1] Thanks!")]
    [InlineData("Hello team, On 12 March street fair at 123 Main St, Toronto ON M5V 2T6 Thanks!", "Hello team, On 12 March street fair at [주소1] Thanks!")]
    [InlineData("Hello team, Health card number 1234567890 ON file Thanks!", "Hello team, Health card number [CA-HEALTH1] ON file Thanks!")]
    [InlineData("Hello team, Health card: 1234 567 890 12 March Thanks!", "Hello team, Health card: [CA-HEALTH1] 12 March Thanks!")]
    [InlineData("Hello team, Driver's licence: A1234-56789-01234 12 March Thanks!", "Hello team, Driver's licence: [CA-LICENCE1] 12 March Thanks!")]
    [InlineData("Hello team, Account number: 12345-004-1234567 12 March Thanks!", "Hello team, Account number: [계좌1] 12 March Thanks!")]
    [InlineData("Hello team, Full name: Marie Tremblay. Thanks!", "Hello team, Full name: [이름1]. Thanks!")]
    public void TheTextNextToAValueIsKeptCharacterForCharacter(string text, string expected) =>
        Assert.Equal(expected, Process(text).WritePlan!.ReplacementText);

    [Fact]
    public void ADateThatCannotStartAnAddress_LeavesOnlyThePostalCodeAsAQuestion()
    {
        var outcome = Process("Hello team, On 12 March we shipped to Toronto ON M5V 2T6 Thanks!");

        Assert.Null(outcome.WritePlan);
        var item = Assert.Single(outcome.DecisionPlan!.Items);
        Assert.Equal(RiskLevel.Level1, item.RiskLevel);
    }

    // QA ca2 case D10: with every country pack on, the sentence after a name must survive. The India name reading used to take ". Thanks" (equal level and evidence, longer span won).
    private static DetectionPipeline AllPacksPipeline()
    {
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, on, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, on);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, on);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, on);
        var india = InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, on);
        return CaGatedOptInOwner.Create(us, jp, uk, br, india, on, on, on, on, on, on, on).CurrentPipeline();
    }

    [Theory]
    [InlineData("Hello team, Full name: Marie Tremblay. Thanks!", "Hello team, Full name: [이름1]. Thanks!")]
    [InlineData("Hello team, Full name: Rahul Sharma. Thanks!", "Hello team, Full name: [이름1]. Thanks!")]
    [InlineData("Hello team, Full name: R. K. Sharma. Thanks!", "Hello team, Full name: [이름1]. Thanks!")]
    public void WithEveryPackOn_TheSentenceAfterANameIsKept(string text, string expected)
    {
        var pipeline = AllPacksPipeline();
        var outcome = new ClipboardPrivacyProcessor(
                () => pipeline, new FakeTrustExceptionProvider(), new FakeProtectionCategorySettingsProvider(ProtectionCategorySettings.AllOn), new FakeUserExceptionProvider([]))
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text));

        Assert.Equal(expected, outcome.WritePlan!.ReplacementText);
    }
}
