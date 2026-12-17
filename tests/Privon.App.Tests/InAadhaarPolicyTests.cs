using Privon.App;
using Privon.BrProductIntegration;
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

// SYNTHETIC DATA ONLY (PRIVON 0.4.4, IN-WP01). What the real ClipboardPrivacyProcessor does with an Aadhaar number written in groups of four with no label (Level 1: a
// question), alone and next to values protected automatically. The choice and activation sources are fakes: no store, key, clipboard or window is used.
public sealed class InAadhaarPolicyTests
{
    private sealed class On : ICountrySettingSource, IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource
    {
        public CountryChoiceState Activation = CountryChoiceState.On;
        CountrySettingObservation ICountrySettingSource.Read() => CountrySettingObservation.AuthenticatedOn;
        CountryChoiceState IUsActivationSource.Read() => Activation;
        CountryChoiceState IJpActivationSource.Read() => Activation;
        CountryChoiceState IUkActivationSource.Read() => Activation;
        CountryChoiceState IBrActivationSource.Read() => Activation;
        CountryChoiceState IInActivationSource.Read() => Activation;
    }

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private static DetectionPipeline IndiaPipeline()
    {
        var off = new On { Activation = CountryChoiceState.Missing };
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, off, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, off);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, off);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, off);
        return InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, on).CurrentPipeline();
    }

    private static ClipboardPrivacyProcessingOutcome Process(
        string text, ProtectionCategorySettings? categories = null, TrustExceptionSnapshot? trust = null, IReadOnlyList<UserExceptionValue>? exceptions = null)
    {
        var pipeline = IndiaPipeline();
        return new ClipboardPrivacyProcessor(
                () => pipeline,
                trust is null ? new FakeTrustExceptionProvider() : new FakeTrustExceptionProvider(trust),
                new FakeProtectionCategorySettingsProvider(categories ?? ProtectionCategorySettings.AllOn),
                new FakeUserExceptionProvider(exceptions ?? []))
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text));
    }

    [Fact]
    public void AGroupedAadhaarAlone_IsAsked_AndNothingIsRewrittenBeforeTheDecision()
    {
        var outcome = Process("ref 2341 2341 2346");

        Assert.Null(outcome.WritePlan);
        var item = Assert.Single(outcome.DecisionPlan!.Items);
        Assert.Equal(RiskLevel.Level1, item.RiskLevel);
    }

    [Fact]
    public void TheSameGroupedAadhaarTwice_IsOneQuestion()
    {
        var outcome = Process("2341 2341 2346 confirmed: 2341 2341 2346");

        Assert.Single(outcome.DecisionPlan!.Items);
    }

    [Fact]
    public void ALabelledAndAnUnlabelledOccurrenceOfOneAadhaar_AreProtectedTogether_WithOnePlaceholderAndOneItem()
    {
        var outcome = Process("Aadhaar: 2341 2341 2346 ref 234123412346");

        Assert.Equal("Aadhaar: [AADHAAR1] ref [AADHAAR1]", outcome.WritePlan!.ReplacementText);
        Assert.Equal(RiskLevel.Level3, Assert.Single(outcome.DecisionPlan!.Items).RiskLevel);
    }

    // The existing O-3 rule: when the copy holds a Level 3 value, the values that would be asked about are protected with it at once.
    [Fact]
    public void WithAnotherLevel3Value_TheGroupedAadhaarIsProtectedAtOnce()
    {
        var outcome = Process("PAN: ABCPD1234E ref 9876 5432 1096 on 15/12/2026 for Rs 1,234");

        Assert.Equal("PAN: [PAN1] ref [AADHAAR1] on 15/12/2026 for Rs 1,234", outcome.WritePlan!.ReplacementText);
    }

    // The existing Level 1 rule, unchanged: without a Level 3 value, a pending question means nothing is rewritten yet -- including a value that alone would be
    // protected at once.
    [Fact]
    public void WithOnlyALevel2Value_TheCopyWaitsForTheDecision()
    {
        var outcome = Process("Mobile: +91 98765 43210 ref 2341 2341 2346");

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
        Assert.Contains(outcome.DecisionPlan!.Items, i => i.RiskLevel == RiskLevel.Level1);
    }

    [Fact]
    public void AKoreanResidentNumberNextToAGroupedAadhaar_ProtectsBothAtOnce()
    {
        var outcome = Process("901231-1234567 ref 2341 2341 2346");

        string replaced = outcome.WritePlan!.ReplacementText;
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);
        Assert.DoesNotContain("2341 2341 2346", replaced, StringComparison.Ordinal);
    }

    [Fact]
    public void APinLabelAlone_IsAQuestion_AndAnAddressWithAPin_IsProtectedAtOnce()
    {
        Assert.Null(Process("Pincode: 560001").WritePlan);
        var address = Process("Ship to Flat 402, Sunrise Apartments, MG Road, Bengaluru - 560001 today");
        Assert.Equal("Ship to [주소1] today", address.WritePlan!.ReplacementText);
    }

    [Fact]
    public void AMaskedAadhaar_IsLeftAlone()
    {
        var outcome = Process("Aadhaar: XXXX XXXX 2346");

        Assert.Null(outcome.WritePlan);
        Assert.Null(outcome.DecisionPlan);
    }

    // ------------------------------------------------------------------------------------------------------------------ India value inside an address
    // The approved policy (Controller, after in2): a LEVEL 3 India value that overlaps an address the Global detector reports keeps Level 3 and covers the whole address. The
    // address is replaced with the India placeholder of the value; the e-mail category, a trusted target and a user exception do not weaken it; and the copy still counts as
    // holding a Level 3 value, so a Level 1 value elsewhere in it is protected at once (O-3). A form the Global detector rejects keeps its value and level.

    private static readonly ProtectionCategorySettings AllCategoriesOff = new(false, false, false, false, false);

    [Fact]
    public void AnAddressHoldingALevel3IndiaValue_IsReplacedWholeWithTheIndiaPlaceholder()
    {
        Assert.Equal("[PAN1]", Process("ravi.ABCPD1234E@gmail.com").WritePlan!.ReplacementText);
        Assert.Equal("[PAN1]", Process("ABCPD1234E (at) gmail.com").WritePlan!.ReplacementText);
        Assert.Equal("[PAN1]", Process("ABCPD1234E@gmail(dot)com").WritePlan!.ReplacementText);
        Assert.Equal("mail [PAN1] and Aadhaar: [AADHAAR1]", Process("mail ravi.ABCPD1234E@gmail.com and Aadhaar: 234123412346").WritePlan!.ReplacementText);
    }

    [Fact]
    public void AnAddressHoldingALevel3IndiaValue_IsStillProtected_WhenTheEmailCategoryIsOff_OrEveryCategoryIsOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn with { EmailEnabled = false }, AllCategoriesOff })
        {
            Assert.Equal("[PAN1]", Process("ravi.ABCPD1234E@gmail.com", categories).WritePlan!.ReplacementText);
            Assert.Equal("Aadhaar: [AADHAAR1]", Process("Aadhaar: 2341 2341 2346@gmail.com", categories).WritePlan!.ReplacementText);
        }

        // a plain address (no India value inside) is the e-mail category's: switched off, it stays as it is
        Assert.Null(Process("write sita@gmail.com", ProtectionCategorySettings.AllOn with { EmailEnabled = false }).WritePlan);
    }

    [Fact]
    public void AnAddressHoldingALevel3IndiaValue_IsStillProtected_WhenTheAddressIsTrustedOrAnException()
    {
        // The canonical value of the address the Global detector reports, as a trusted public value and as a user exception.
        var email = DetectionPipeline.CreateDefault().Detect("ravi.ABCPD1234E@gmail.com").Candidates.Single(c => c.PiiType == PiiType.Email).Canonical!.Value;
        var trust = new TrustExceptionSnapshot(trustedPublic: [new TrustedPublicValue(email.PiiType, email)], exceptions: [new AmbiguousExceptionValue(email.PiiType, email)]);

        Assert.Equal("[PAN1]", Process("ravi.ABCPD1234E@gmail.com", trust: trust).WritePlan!.ReplacementText);
        Assert.Equal("[PAN1]", Process("ravi.ABCPD1234E@gmail.com", exceptions: [new UserExceptionValue(email.PiiType, email)]).WritePlan!.ReplacementText);
    }

    [Fact]
    public void AnAddressHoldingALevel3IndiaValue_NextToALevel1Value_ProtectsTheWholeCopyAtOnce()
    {
        var outcome = Process("ravi.ABCPD1234E@gmail.com and Pincode: 560001");

        Assert.Equal("[PAN1] and Pincode: [주소1]", outcome.WritePlan!.ReplacementText);
        Assert.DoesNotContain("ABCPD1234E", outcome.WritePlan.ReplacementText, StringComparison.Ordinal);
    }

    [Fact]
    public void APartlyOverlappingAddress_LeavesNoPartOfTheValueOrTheAddressInClear()
    {
        var outcome = Process("Aadhaar: 2341 2341 2346@gmail.com");

        Assert.Equal("Aadhaar: [AADHAAR1]", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void AValueTheGlobalDetectorDoesNotCover_KeepsLevel3_AndProtectsTheWholeCopyAtOnce()
    {
        var outcome = Process("ref ABCPD1234E@gmail.com- and Pincode: 560001");

        Assert.Equal("ref [PAN1]@gmail.com- and Pincode: [주소1]", outcome.WritePlan!.ReplacementText);
    }

    [Fact]
    public void ALevel2ValueInsideAnAddress_IsLeftToTheAddress_AndKeepsTheEmailCategory()
    {
        Assert.Equal("mail [이메일1]", Process("mail ravi.9876543210@gmail.com").WritePlan!.ReplacementText);
        Assert.Null(Process("mail ravi.9876543210@gmail.com", ProtectionCategorySettings.AllOn with { EmailEnabled = false }).WritePlan);
    }

    [Fact]
    public void AUpiAddress_KeepsItsLevel3Protection_NextToALevel1Value()
    {
        var outcome = Process("UPI ID: rahul@okaxis and Pincode: 560001");

        Assert.Equal("UPI ID: [UPI-ID1] and Pincode: [주소1]", outcome.WritePlan!.ReplacementText);
    }

    // A value below Level 3 that only PARTLY overlaps an address (India's own phone and name values; the same shared helper as Brazil): the e-mail setting must not cut the
    // protected range of the value -- no part of the value is left in clear with e-mail off.
    [Fact]
    public void APhoneThatPartlyOverlapsAnAddress_IsNotLeftHalfInClear_WithTheEmailCategoryOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn, ProtectionCategorySettings.AllOn with { EmailEnabled = false } })
        {
            string replaced = Process("Mobile: 98765 43210@ybl.in", categories).WritePlan!.ReplacementText;
            Assert.DoesNotContain("98765", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("43210", replaced, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ANameThatPartlyOverlapsAnAddress_IsNotLeftHalfInClear_WithTheEmailCategoryOff()
    {
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn, ProtectionCategorySettings.AllOn with { EmailEnabled = false } })
        {
            string replaced = Process("Full Name: Rahul Sharma.rs@gmail.com", categories).WritePlan!.ReplacementText;
            Assert.DoesNotContain("Rahul", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("Sharma", replaced, StringComparison.Ordinal);
        }
    }
}
