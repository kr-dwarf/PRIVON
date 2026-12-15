using Privon.Storage;
using Privon.UkProductIntegration;

namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The read-only projection of the United Kingdom pack's SAVED state onto the one tray menu line. It turns two store reads (the activation record and, only when
//       the activation is intact, the country choice) into a short menu text and a tooltip.
// TRUTH: It reports what the records say, through the canonical UkOptInGateRules and the existing choice contract (only an authenticated Off stops an activated
//        pack; every other choice state keeps it running). It is NOT a statement that UK detectors are running, that anything copied was protected, or that a
//        send is safe. "Missing" means no verified activation record was found; it is not proof that the user never enabled the UK pack, and a damaged or replaced
//        file looks the same. The two records live in two separate files with no common revision, so no statement here claims they were read as one consistent pair.
// FROZEN: Describes the United Kingdom pack only. It makes no claim about Korean, Global, U.S. or Japan detection. It never changes, repairs or re-enables anything.
// DO_NOT: Call it a pipeline-readiness report, build or resolve a pipeline for it, write a record, resolve the key, show an earlier state when a read failed (that
//         is Unknown), or use it to decide what is detected.
// NAVIGATE: CountryChoiceService.ReadUkReadiness (the only producer of the snapshot); PrivonAppUiBridge.RenderUkReadiness (the only caller);
//           WinFormsTrayIconSurface.SetUkReadiness (the menu item); UkOptInGateRules (the gate this reuses).

internal readonly record struct UkReadinessSnapshot(UkOptInGate Gate, CountryChoiceState Activation, CountryChoiceState? Choice, bool MasterKeyUnavailable);

internal enum UkReadinessKind
{
    NotEnabled,

    DisabledByUser,

    EnabledConfigured,

    EnabledDefaultChoiceUnverified,

    ActivationUnverified,

    Unknown,
}

internal sealed record UkReadinessPresentation(UkReadinessKind Kind, string MenuText, string Detail);

internal static class UkReadinessPresenter
{
    internal const string ScopeNote = "This line describes United Kingdom detection only.";

    internal const string SettingsOnlyNote = "It reflects saved settings only; it does not show that detectors are running, that anything you copied was protected, or that a send is safe.";

    internal const string SharedFileNote =
        "Enablement records can be kept in a file shared with another country's setting; saving a new setting over a missing or damaged file replaces that file as a whole.";

    internal const string NotEnabledMenuText = "UK Detection: Not Enabled";
    internal const string DisabledMenuText = "UK Detection: Off (your setting)";
    internal const string ConfiguredMenuText = "UK Detection: On (configured)";
    internal const string DefaultChoiceMenuText = "UK Detection: On (saved setting unverified)";
    internal const string UnverifiedMenuText = "UK Detection: Off (enablement record unverified)";
    internal const string UnknownMenuText = "UK Detection: status cannot be determined";

    public static UkReadinessPresentation Present(UkReadinessSnapshot snapshot)
    {
        switch (snapshot.Gate)
        {
            case UkOptInGate.NotSelected:
                // Without a usable key every read is "cannot be verified", never Missing: that combination is inconsistent and is not shown as a state.
                if (snapshot.MasterKeyUnavailable) return Unknown();
                return new(UkReadinessKind.NotEnabled, NotEnabledMenuText,
                    "No verified record shows that United Kingdom detection was enabled, so UK detectors are not part of detection. This is not proof that it was never enabled: "
                    + "a missing or replaced settings file looks the same. Enable it in Settings if you want it. " + ScopeNote);

            case UkOptInGate.Unverifiable:
                return new(UkReadinessKind.ActivationUnverified, UnverifiedMenuText, UnverifiedDetail(snapshot));

            case UkOptInGate.OptedIn:
                // An intact activation cannot coexist with an unavailable key, and the choice is always read once the gate is open: anything else is inconsistent.
                if (snapshot.MasterKeyUnavailable || snapshot.Choice is not { } choice) return Unknown();
                return choice switch
                {
                    CountryChoiceState.Off => new(UkReadinessKind.DisabledByUser, DisabledMenuText,
                        "United Kingdom detection was enabled, and your saved setting turns it off. UK detectors do not run while this setting is Off. " + ScopeNote),
                    CountryChoiceState.On => new(UkReadinessKind.EnabledConfigured, ConfiguredMenuText,
                        "United Kingdom detection is enabled and your saved setting is On. " + SettingsOnlyNote + " " + ScopeNote),
                    CountryChoiceState.Missing or CountryChoiceState.Corrupt or CountryChoiceState.Unauthenticated or CountryChoiceState.UnknownVersion =>
                        new(UkReadinessKind.EnabledDefaultChoiceUnverified, DefaultChoiceMenuText, DefaultChoiceDetail(choice)),
                    _ => Unknown(),
                };

            default:
                return Unknown();
        }
    }

    public static UkReadinessPresentation Unknown() =>
        new(UkReadinessKind.Unknown, UnknownMenuText, "The saved state of United Kingdom detection could not be read just now. Do not assume it is on or off. " + ScopeNote);

    private static string DefaultChoiceDetail(CountryChoiceState choice)
    {
        string basis = choice switch
        {
            CountryChoiceState.Missing => "No saved United Kingdom on/off setting was found, so the default (on) applies.",
            CountryChoiceState.UnknownVersion => "The saved United Kingdom on/off setting was written by a newer version and cannot be read, so the default (on) applies.",
            _ => "The saved United Kingdom on/off setting could not be verified, so the default (on) applies. It is not confirmed as your own choice.",
        };
        return "United Kingdom detection is enabled. " + basis + " " + SettingsOnlyNote + " " + ScopeNote;
    }

    private static string UnverifiedDetail(UkReadinessSnapshot snapshot)
    {
        // A save is refused when the key is unavailable or the record is of a newer version, so the shared-file note applies only to the other causes.
        if (snapshot.MasterKeyUnavailable)
            return "Saved settings are currently unavailable, so the United Kingdom enablement record cannot be verified. UK detection is off. This is not a choice you made. " + ScopeNote;
        if (snapshot.Activation == CountryChoiceState.UnknownVersion)
            return "The United Kingdom enablement record was written by a newer version and cannot be changed here. UK detection is off. This is not a choice you made. " + ScopeNote;
        return "The United Kingdom enablement record could not be verified, so UK detection is off. This is not a choice you made. Open Settings to enable it again. "
            + SharedFileNote + " " + ScopeNote;
    }
}
