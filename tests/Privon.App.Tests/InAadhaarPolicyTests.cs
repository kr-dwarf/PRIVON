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

    private static ClipboardPrivacyProcessingOutcome Process(string text)
    {
        var off = new On { Activation = CountryChoiceState.Missing };
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, off, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, off);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, off);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, off);
        var india = InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, on);
        return new ClipboardPrivacyProcessor(() => india.CurrentPipeline(), new FakeTrustExceptionProvider())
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

    // ------------------------------------------------------------------------------------------------------------------ India value inside an address (review of in1)
    // The Level 3 policy, as it stands: a value that lies inside an address the Global detector reports is covered as part of that address (Level 2); a value the Global
    // detector does not cover keeps Level 3, which protects the whole copy at once.

    [Fact]
    public void AnAddressHoldingAnIndiaValue_IsReplacedWhole()
    {
        Assert.Equal("[이메일1]", Process("ravi.ABCPD1234E@gmail.com").WritePlan!.ReplacementText);
        Assert.Equal("[이메일1]", Process("ABCPD1234E (at) gmail.com").WritePlan!.ReplacementText);
        Assert.Equal("[이메일1]", Process("ABCPD1234E@gmail(dot)com").WritePlan!.ReplacementText);
    }

    [Fact]
    public void AValueTheGlobalDetectorDoesNotCover_KeepsLevel3_AndProtectsTheWholeCopyAtOnce()
    {
        var outcome = Process("ref ABCPD1234E@gmail.com- and Pincode: 560001");

        string replaced = outcome.WritePlan!.ReplacementText;
        Assert.DoesNotContain("ABCPD1234E", replaced, StringComparison.Ordinal);
        Assert.DoesNotContain("560001", replaced, StringComparison.Ordinal);
    }

    // A decision for the Controller (reported, not changed here): the value inside an address no longer counts as a Level 3 value, so a Level 1 value elsewhere in the same copy
    // keeps the whole copy waiting for the decision, the address included (the existing Level 1 rule). With India off the address alone is replaced at once.
    [Fact]
    public void AnAddressHoldingAnIndiaValue_NextToALevel1Value_WaitsForTheDecision()
    {
        var outcome = Process("ravi.ABCPD1234E@gmail.com and Pincode: 560001");

        Assert.Null(outcome.WritePlan);
        Assert.Equal(RiskLevel.Level1, Assert.Single(outcome.DecisionPlan!.Items).RiskLevel);
    }

    [Fact]
    public void AUpiAddress_KeepsItsLevel3Protection_NextToALevel1Value()
    {
        var outcome = Process("UPI ID: rahul@okaxis and Pincode: 560001");

        Assert.Equal("UPI ID: [UPI-ID1] and Pincode: [주소1]", outcome.WritePlan!.ReplacementText);
    }
}
