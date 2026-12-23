using Privon.Storage;
using Privon.CaProductIntegration;

namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The read-only projection of the Canada pack's SAVED state onto the one tray menu line. It turns two store reads (the activation record and, only when
//       the activation is intact, the country choice) into a short menu text and a tooltip.
// TRUTH: It reports what the records say, through the canonical CaOptInGateRules and the existing choice contract (only an authenticated Off stops an activated
//        pack; every other choice state keeps it running). It is NOT a statement that Canada detectors are running, that anything copied was protected, or that a
//        send is safe. "Missing" means no verified activation record was found; it is not proof that the user never enabled the Canada pack, and a damaged or replaced
//        file looks the same. The two records live in two separate files with no common revision, so no statement here claims they were read as one consistent pair.
// FROZEN: Describes the Canada pack only. It makes no claim about Korean, Global, U.S. or Japan detection. It never changes, repairs or re-enables anything.
// DO_NOT: Call it a pipeline-readiness report, build or resolve a pipeline for it, write a record, resolve the key, show an earlier state when a read failed (that
//         is Unknown), or use it to decide what is detected.
// NAVIGATE: CountryChoiceService.ReadInReadiness (the only producer of the snapshot); PrivonAppUiBridge.RenderInReadiness (the only caller);
//           WinFormsTrayIconSurface.SetInReadiness (the menu item); CaOptInGateRules (the gate this reuses).

internal readonly record struct CaReadinessSnapshot(CaOptInGate Gate, CountryChoiceState Activation, CountryChoiceState? Choice, bool MasterKeyUnavailable);

internal enum CaReadinessKind
{
    NotEnabled,

    DisabledByUser,

    EnabledConfigured,

    EnabledDefaultChoiceUnverified,

    ActivationUnverified,

    Unknown,
}

internal sealed record CaReadinessPresentation(CaReadinessKind Kind, string MenuText, string Detail);

internal static class CaReadinessPresenter
{
    // 0.5.0: the words come from CountryReadiness, shared by the packs whose lines read the same way.
    private static readonly CountryNames Names = new("Canada", "Canada", "캐나다");

    internal static string ScopeNote => CountryReadiness.ScopeNote(Names);
    internal static string SettingsOnlyNote => CountryReadiness.SettingsOnlyNote;
    internal static string SharedFileNote => CountryReadiness.SharedFileNote;

    internal static string NotEnabledMenuText => CountryReadiness.NotEnabledMenu(Names);
    internal static string DisabledMenuText => CountryReadiness.DisabledMenu(Names);
    internal static string ConfiguredMenuText => CountryReadiness.ConfiguredMenu(Names);
    internal static string DefaultChoiceMenuText => CountryReadiness.DefaultChoiceMenu(Names);
    internal static string UnverifiedMenuText => CountryReadiness.UnverifiedMenu(Names);
    internal static string UnknownMenuText => CountryReadiness.UnknownMenu(Names);

    public static CaReadinessPresentation Present(CaReadinessSnapshot snapshot)
    {
        var gate = snapshot.Gate switch
        {
            CaOptInGate.NotSelected => CountryGate.NotSelected,
            CaOptInGate.Unverifiable => CountryGate.Unverifiable,
            CaOptInGate.OptedIn => CountryGate.OptedIn,
            _ => CountryGate.Other,
        };
        return From(CountryReadiness.Present(Names, gate, snapshot.Activation, snapshot.Choice, snapshot.MasterKeyUnavailable));
    }

    public static CaReadinessPresentation Unknown() => From(CountryReadiness.Unknown(Names));

    private static CaReadinessPresentation From((CountryReadinessKind Kind, string MenuText, string Detail) line)
    {
        var kind = line.Kind switch
        {
            CountryReadinessKind.NotEnabled => CaReadinessKind.NotEnabled,
            CountryReadinessKind.DisabledByUser => CaReadinessKind.DisabledByUser,
            CountryReadinessKind.EnabledConfigured => CaReadinessKind.EnabledConfigured,
            CountryReadinessKind.EnabledDefaultChoiceUnverified => CaReadinessKind.EnabledDefaultChoiceUnverified,
            CountryReadinessKind.ActivationUnverified => CaReadinessKind.ActivationUnverified,
            _ => CaReadinessKind.Unknown,
        };
        return new(kind, line.MenuText, line.Detail);
    }
}
