using Privon.App;
using Privon.BrProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.4, IN-WP01 follow-up). What the real ClipboardPrivacyProcessor does with an identified Brazilian CPF that stands inside an e-mail address:
// the Level 3 policy is the same as for India (the value keeps Level 3 and covers the whole address), so the e-mail category, a trusted target or a user exception cannot
// leave the digits in clear. Before, a repeat of an identified CPF inside an address was lowered to Level 2 and left to the address. The choice and activation sources are fakes.
public sealed class BrAddressLevel3PolicyTests
{
    private sealed class On : ICountrySettingSource, IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource
    {
        public CountryChoiceState Activation = CountryChoiceState.On;
        CountrySettingObservation ICountrySettingSource.Read() => CountrySettingObservation.AuthenticatedOn;
        CountryChoiceState IUsActivationSource.Read() => Activation;
        CountryChoiceState IJpActivationSource.Read() => Activation;
        CountryChoiceState IUkActivationSource.Read() => Activation;
        CountryChoiceState IBrActivationSource.Read() => Activation;
    }

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private static readonly ProtectionCategorySettings EmailOff = ProtectionCategorySettings.AllOn with { EmailEnabled = false };

    private static ClipboardPrivacyProcessingOutcome Process(
        string text, ProtectionCategorySettings? categories = null, TrustExceptionSnapshot? trust = null, IReadOnlyList<UserExceptionValue>? exceptions = null)
    {
        var off = new On { Activation = CountryChoiceState.Missing };
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, off, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, off);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, off);
        var pipeline = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, on).CurrentPipeline();
        return new ClipboardPrivacyProcessor(
                () => pipeline,
                trust is null ? new FakeTrustExceptionProvider() : new FakeTrustExceptionProvider(trust),
                new FakeProtectionCategorySettingsProvider(categories ?? ProtectionCategorySettings.AllOn),
                new FakeUserExceptionProvider(exceptions ?? []))
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text));
    }

    private const string RepeatInAddress = "CPF 529.982.247-25 email joao.52998224725@mail.test";

    [Fact]
    public void ACpfRepeatedInsideAnAddress_IsReplacedWithTheSamePlaceholderAsTheCpf()
    {
        Assert.Equal("CPF [CPF1] email [CPF1]", Process(RepeatInAddress).WritePlan!.ReplacementText);
    }

    [Fact]
    public void ACpfRepeatedInsideAnAddress_IsStillProtected_WhenTheEmailCategoryIsOff()
    {
        Assert.Equal("CPF [CPF1] email [CPF1]", Process(RepeatInAddress, EmailOff).WritePlan!.ReplacementText);
    }

    [Fact]
    public void ACpfRepeatedInsideAnAddress_IsStillProtected_WhenTheAddressIsTrustedOrAnException()
    {
        var email = DetectionPipeline.CreateDefault().Detect(RepeatInAddress).Candidates.Single(c => c.PiiType == PiiType.Email).Canonical!.Value;
        var trust = new TrustExceptionSnapshot(trustedPublic: [new TrustedPublicValue(email.PiiType, email)], exceptions: [new AmbiguousExceptionValue(email.PiiType, email)]);

        Assert.Equal("CPF [CPF1] email [CPF1]", Process(RepeatInAddress, trust: trust).WritePlan!.ReplacementText);
        Assert.Equal("CPF [CPF1] email [CPF1]", Process(RepeatInAddress, exceptions: [new UserExceptionValue(email.PiiType, email)]).WritePlan!.ReplacementText);
    }

    [Fact]
    public void ACpfAtTheEdgeOfAnAddress_LeavesNoPartOfTheAddressInClear()
    {
        Assert.Equal("CPF: [CPF1]", Process("CPF: 529.982.247-25@mail.test", EmailOff).WritePlan!.ReplacementText);
        Assert.Equal("[CPF1]", Process("joao.529.982.247-25@mail.test", EmailOff).WritePlan!.ReplacementText);
    }

    [Fact]
    public void AnAddressWithoutAnIdentifiedCpf_IsStillTheEmailCategorys()
    {
        Assert.Equal("mail [이메일1]", Process("mail joao.52998224725@mail.test").WritePlan!.ReplacementText);
        Assert.Null(Process("mail joao.52998224725@mail.test", EmailOff).WritePlan);
    }

    // ------------------------------------------------------------------------------------------------------------------ a value below Level 3 that only PARTLY overlaps an address
    // The category of the value (CNPJ, address line, name) is active whatever the e-mail setting is: the e-mail setting must not cut the protected range of the value. The value is
    // protected whole; the part of the address outside it is the e-mail category's (replaced when e-mail is on, left when off). Where the address would win the shared resolver
    // (it is longer than the value), the value and the address are replaced together as the value (a value is never left half in clear).
    [Fact]
    public void ACnpjThatPartlyOverlapsAnAddress_IsProtectedWhole_AndTheRestOfTheAddressFollowsTheEmailCategory()
    {
        Assert.Equal("CNPJ: [CNPJ1][이메일1]", Process("CNPJ: 11.222.333/0001-81@mail.test").WritePlan!.ReplacementText);
        Assert.Equal("CNPJ: [CNPJ1]@mail.test", Process("CNPJ: 11.222.333/0001-81@mail.test", EmailOff).WritePlan!.ReplacementText);
    }

    [Fact]
    public void AnAddressLinePartlyOverlappingAnAddress_IsProtectedWhole_WhateverTheEmailSetting()
    {
        Assert.Equal("[주소1][이메일1]", Process("Rua das Flores, 123@mail.test").WritePlan!.ReplacementText);
        Assert.Equal("[주소1]@mail.test", Process("Rua das Flores, 123@mail.test", EmailOff).WritePlan!.ReplacementText);
    }

    [Fact]
    public void AValueThatTheLongerAddressWouldWin_IsReplacedTogetherWithTheAddress_WhateverTheEmailSetting()
    {
        // "Maria da Silva" (14) is shorter than the address "Silva@mail.test" (15) that starts inside it
        foreach (var categories in new[] { ProtectionCategorySettings.AllOn, EmailOff })
        {
            string replaced = Process("Nome completo: Maria da Silva@mail.test", categories).WritePlan!.ReplacementText;
            Assert.DoesNotContain("Silva", replaced, StringComparison.Ordinal);
            Assert.DoesNotContain("Maria", replaced, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void APartlyOverlappingValue_WhoseAddressIsTrustedOrAnException_IsStillProtectedWhole()
    {
        const string text = "CNPJ: 11.222.333/0001-81@mail.test";
        var email = DetectionPipeline.CreateDefault().Detect(text).Candidates.Single(c => c.PiiType == PiiType.Email).Canonical!.Value;
        var trust = new TrustExceptionSnapshot(trustedPublic: [new TrustedPublicValue(email.PiiType, email)], exceptions: [new AmbiguousExceptionValue(email.PiiType, email)]);

        Assert.DoesNotContain("0001-81", Process(text, trust: trust).WritePlan!.ReplacementText, StringComparison.Ordinal);
        Assert.DoesNotContain("0001-81", Process(text, exceptions: [new UserExceptionValue(email.PiiType, email)]).WritePlan!.ReplacementText, StringComparison.Ordinal);
    }
}
