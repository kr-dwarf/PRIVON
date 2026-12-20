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

// SYNTHETIC DATA ONLY (PRIVON 0.4.7, COMMON-WP01). Builds the SHIPPED owner chain (us -> jp -> uk -> br -> in -> ca -> au) from fake choice and activation sources (no store, no DPAPI)
// with exactly the named packs turned on, and runs text through the real ClipboardPrivacyProcessor, so what a test sees is what the product would write to the clipboard.
internal static class CommonWpRig
{
    private sealed class Source : ICountrySettingSource, IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource, IAuActivationSource
    {
        public CountryChoiceState Activation = CountryChoiceState.Missing;
        CountrySettingObservation ICountrySettingSource.Read() => Activation == CountryChoiceState.On ? CountrySettingObservation.AuthenticatedOn : CountrySettingObservation.Missing;
        CountryChoiceState IUsActivationSource.Read() => Activation;
        CountryChoiceState IJpActivationSource.Read() => Activation;
        CountryChoiceState IUkActivationSource.Read() => Activation;
        CountryChoiceState IBrActivationSource.Read() => Activation;
        CountryChoiceState IInActivationSource.Read() => Activation;
        CountryChoiceState ICaActivationSource.Read() => Activation;
        CountryChoiceState IAuActivationSource.Read() => Activation;
    }

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT", PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    public static readonly ProtectionCategorySettings EmailOff = ProtectionCategorySettings.AllOn with { EmailEnabled = false };

    /// <summary>The pipeline the product serves when exactly <paramref name="packs"/> (any of us, jp, uk, br, in, ca, au) are on.</summary>
    public static DetectionPipeline Pipeline(params string[] packs)
    {
        Source S(string name) => new() { Activation = packs.Contains(name) ? CountryChoiceState.On : CountryChoiceState.Missing };
        Source us = S("us"), jp = S("jp"), uk = S("uk"), br = S("br"), india = S("in"), ca = S("ca"), au = S("au");
        var usOwner = UsGatedOptInOwner.Create(us, us, UsAuthoritySet.Production);
        var jpOwner = JpGatedOptInOwner.Create(usOwner, us, jp, jp);
        var ukOwner = UkGatedOptInOwner.Create(usOwner, jpOwner, us, jp, uk, uk);
        var brOwner = BrGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, us, jp, uk, br, br);
        var inOwner = InGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, us, jp, uk, br, india, india);
        var caOwner = CaGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, inOwner, us, jp, uk, br, india, ca, ca);
        return AuGatedOptInOwner.Create(usOwner, jpOwner, ukOwner, brOwner, inOwner, caOwner, us, jp, uk, br, india, ca, au, au).CurrentPipeline();
    }

    /// <summary>What the product writes back for <paramref name="text"/>, or null when it writes nothing.</summary>
    public static string? Write(DetectionPipeline pipeline, string text, ProtectionCategorySettings? categories = null) =>
        new ClipboardPrivacyProcessor(
                () => pipeline,
                new FakeTrustExceptionProvider(),
                new FakeProtectionCategorySettingsProvider(categories ?? ProtectionCategorySettings.AllOn),
                new FakeUserExceptionProvider([]))
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 7, HasReliableSequence: true, Text: text))
            .WritePlan?.ReplacementText;
}
