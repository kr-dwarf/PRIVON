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

// SYNTHETIC DATA ONLY (PRIVON 0.4.3, BR-WP01). What the real ClipboardPrivacyProcessor does with a CPF written without a label and without separators (Level 1: a
// question), alone and next to values protected automatically. The choice and activation sources are fakes: no store, key, clipboard or window is used.
public sealed class BrBareCpfPolicyTests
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

    private static ClipboardPrivacyProcessingOutcome Process(string text)
    {
        var off = new On { Activation = CountryChoiceState.Missing };
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, off, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, off);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, off);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, on);
        return new ClipboardPrivacyProcessor(() => br.CurrentPipeline(), new FakeTrustExceptionProvider())
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text));
    }

    [Fact]
    public void ABareCpfAlone_IsAsked_AndNothingIsRewrittenBeforeTheDecision()
    {
        var outcome = Process("pedido 11144477735");

        Assert.Null(outcome.WritePlan);
        var item = Assert.Single(outcome.DecisionPlan!.Items);
        Assert.Equal(RiskLevel.Level1, item.RiskLevel);
    }

    [Fact]
    public void TheSameBareCpfTwice_IsOneQuestion()
    {
        var outcome = Process("11144477735 confirmado: 11144477735");

        Assert.Single(outcome.DecisionPlan!.Items);
    }

    [Fact]
    public void ALabelledAndABareOccurrenceOfOneCpf_AreProtectedTogether_WithOnePlaceholderAndOneItem()
    {
        var outcome = Process("CPF: 111.444.777-35 ref 11144477735");

        Assert.Equal("CPF: [CPF1] ref [CPF1]", outcome.WritePlan!.ReplacementText);
        Assert.Equal(RiskLevel.Level3, Assert.Single(outcome.DecisionPlan!.Items).RiskLevel);
    }

    // The existing O-3 rule: when the copy holds a Level 3 value, the values that would be asked about are protected with it at once.
    [Fact]
    public void WithAnotherLevel3Value_TheBareCpfIsProtectedAtOnce()
    {
        var outcome = Process("CPF: 111.444.777-35 ref 52998224725 em 15/12/2026 R$ 1.234,56");

        Assert.Equal("CPF: [CPF1] ref [CPF2] em 15/12/2026 R$ 1.234,56", outcome.WritePlan!.ReplacementText);
    }

    // The existing Level 1 rule, unchanged: without a Level 3 value, a pending question means nothing is rewritten yet -- including a value that alone would be
    // protected at once. A bare CPF makes this case more frequent for Brazilian text.
    [Fact]
    public void WithOnlyALevel2Value_TheCopyWaitsForTheDecision()
    {
        var outcome = Process("Celular: (11) 91234-5678 ref 52998224725");

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
        Assert.Contains(outcome.DecisionPlan!.Items, i => i.RiskLevel == RiskLevel.Level1);
    }

    [Fact]
    public void AKoreanResidentNumberNextToABareCpf_ProtectsBothAtOnce()
    {
        var outcome = Process("901231-1234567 ref 11144477735");

        string replaced = outcome.WritePlan!.ReplacementText;
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);
        Assert.DoesNotContain("11144477735", replaced, StringComparison.Ordinal);
    }
}
