using Privon.Storage;
using Privon.AuProductIntegration;

namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The read-only projection of the Australia pack's SAVED state onto the one tray menu line. It turns two store reads (the activation record and, only when
//       the activation is intact, the country choice) into a short menu text and a tooltip.
// TRUTH: It reports what the records say, through the canonical AuOptInGateRules and the existing choice contract (only an authenticated Off stops an activated
//        pack; every other choice state keeps it running). It is NOT a statement that Australia detectors are running, that anything copied was protected, or that a
//        send is safe. "Missing" means no verified activation record was found; it is not proof that the user never enabled the Australia pack, and a damaged or replaced
//        file looks the same. The two records live in two separate files with no common revision, so no statement here claims they were read as one consistent pair.
// FROZEN: Describes the Australia pack only. It makes no claim about Korean, Global, U.S. or Japan detection. It never changes, repairs or re-enables anything.
// DO_NOT: Call it a pipeline-readiness report, build or resolve a pipeline for it, write a record, resolve the key, show an earlier state when a read failed (that
//         is Unknown), or use it to decide what is detected.
// NAVIGATE: CountryChoiceService.ReadInReadiness (the only producer of the snapshot); PrivonAppUiBridge.RenderInReadiness (the only caller);
//           WinFormsTrayIconSurface.SetInReadiness (the menu item); AuOptInGateRules (the gate this reuses).

internal readonly record struct AuReadinessSnapshot(AuOptInGate Gate, CountryChoiceState Activation, CountryChoiceState? Choice, bool MasterKeyUnavailable);

internal enum AuReadinessKind
{
    NotEnabled,

    DisabledByUser,

    EnabledConfigured,

    EnabledDefaultChoiceUnverified,

    ActivationUnverified,

    Unknown,
}

internal sealed record AuReadinessPresentation(AuReadinessKind Kind, string MenuText, string Detail);

internal static class AuReadinessPresenter
{
    internal const string ScopeNote = "This line describes Australia detection only.";

    internal const string SettingsOnlyNote = "It reflects saved settings only; it does not show that detectors are running, that anything you copied was protected, or that a send is safe.";

    internal const string SharedFileNote =
        "Enablement records can be kept in a file shared with another country's setting; saving a new setting over a missing or damaged file replaces that file as a whole.";

    internal const string NotEnabledMenuText = "Australia Detection: Not Enabled";
    internal const string DisabledMenuText = "Australia Detection: Off (your setting)";
    internal const string ConfiguredMenuText = "Australia Detection: On (configured)";
    internal const string DefaultChoiceMenuText = "Australia Detection: On (saved setting unverified)";
    internal const string UnverifiedMenuText = "Australia Detection: Off (enablement record unverified)";
    internal const string UnknownMenuText = "Australia Detection: status cannot be determined";

    public static AuReadinessPresentation Present(AuReadinessSnapshot snapshot)
    {
        switch (snapshot.Gate)
        {
            case AuOptInGate.NotSelected:
                // Without a usable key every read is "cannot be verified", never Missing: that combination is inconsistent and is not shown as a state.
                if (snapshot.MasterKeyUnavailable) return Unknown();
                return new(AuReadinessKind.NotEnabled, NotEnabledMenuText,
                    "No verified record shows that Australia detection was enabled, so Australia detectors are not part of detection. This is not proof that it was never enabled: "
                    + "a missing or replaced settings file looks the same. Enable it in Settings if you want it. " + ScopeNote);

            case AuOptInGate.Unverifiable:
                return new(AuReadinessKind.ActivationUnverified, UnverifiedMenuText, UnverifiedDetail(snapshot));

            case AuOptInGate.OptedIn:
                // An intact activation cannot coexist with an unavailable key, and the choice is always read once the gate is open: anything else is inconsistent.
                if (snapshot.MasterKeyUnavailable || snapshot.Choice is not { } choice) return Unknown();
                return choice switch
                {
                    CountryChoiceState.Off => new(AuReadinessKind.DisabledByUser, DisabledMenuText,
                        "Australia detection was enabled, and your saved setting turns it off. Australia detectors do not run while this setting is Off. " + ScopeNote),
                    CountryChoiceState.On => new(AuReadinessKind.EnabledConfigured, ConfiguredMenuText,
                        "Australia detection is enabled and your saved setting is On. " + SettingsOnlyNote + " " + ScopeNote),
                    CountryChoiceState.Missing or CountryChoiceState.Corrupt or CountryChoiceState.Unauthenticated or CountryChoiceState.UnknownVersion =>
                        new(AuReadinessKind.EnabledDefaultChoiceUnverified, DefaultChoiceMenuText, DefaultChoiceDetail(choice)),
                    _ => Unknown(),
                };

            default:
                return Unknown();
        }
    }

    public static AuReadinessPresentation Unknown() =>
        new(AuReadinessKind.Unknown, UnknownMenuText, "The saved state of Australia detection could not be read just now. Do not assume it is on or off. " + ScopeNote);

    private static string DefaultChoiceDetail(CountryChoiceState choice)
    {
        string basis = choice switch
        {
            CountryChoiceState.Missing => "No saved Australia on/off setting was found, so the default (on) applies.",
            CountryChoiceState.UnknownVersion => "The saved Australia on/off setting was written by a newer version and cannot be read, so the default (on) applies.",
            _ => "The saved Australia on/off setting could not be verified, so the default (on) applies. It is not confirmed as your own choice.",
        };
        return "Australia detection is enabled. " + basis + " " + SettingsOnlyNote + " " + ScopeNote;
    }

    private static string UnverifiedDetail(AuReadinessSnapshot snapshot)
    {
        // A save is refused when the key is unavailable or the record is of a newer version, so the shared-file note applies only to the other causes.
        if (snapshot.MasterKeyUnavailable)
            return "Saved settings are currently unavailable, so the Australia enablement record cannot be verified. Australia detection is off. This is not a choice you made. " + ScopeNote;
        if (snapshot.Activation == CountryChoiceState.UnknownVersion)
            return "The Australia enablement record was written by a newer version and cannot be changed here. Australia detection is off. This is not a choice you made. " + ScopeNote;
        return "The Australia enablement record could not be verified, so Australia detection is off. This is not a choice you made. Open Settings to enable it again. "
            + SharedFileNote + " " + ScopeNote;
    }
}
