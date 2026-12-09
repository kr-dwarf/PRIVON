using Privon.JpProductIntegration;
using Privon.Storage;

namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The read-only projection of the Japan pack's SAVED state onto the one tray menu line. It turns two store reads (the activation record and, only when
//       the activation is intact, the country choice) into a short menu text and a tooltip.
// TRUTH: It reports what the records say, through the canonical JpOptInGateRules and the existing choice contract (only an authenticated Off stops an activated
//        pack; every other choice state keeps it running). It is NOT a statement that Japan detectors are running, that anything copied was protected, or that a
//        send is safe. "Missing" means no verified activation record was found; it is not proof that the user never enabled Japan, and a damaged or replaced file
//        looks the same. The two records live in two separate files with no common revision, so no statement here claims they were read as one consistent pair.
// FROZEN: Describes Japan only. It makes no claim about Korean, Global or U.S. detection. It never changes, repairs or re-enables anything.
// DO_NOT: Call it a pipeline-readiness report, build or resolve a pipeline for it, write a record, resolve the key, show an earlier state when a read failed (that
//         is Unknown), or use it to decide what is detected.
// NAVIGATE: CountryChoiceService.ReadJapanReadiness (the only producer of the snapshot); PrivonAppUiBridge.RenderJapanReadiness (the only caller);
//           WinFormsTrayIconSurface.SetJapanReadiness (the menu item); JpOptInGateRules (the gate this reuses).

/// <summary>
/// The raw facts one render is drawn from. <see cref="Choice"/> is null whenever the choice was not read (the gate is not open), and it is never a default.
/// </summary>
internal readonly record struct JapanReadinessSnapshot(JpOptInGate Gate, CountryChoiceState Activation, CountryChoiceState? Choice, bool MasterKeyUnavailable);

internal enum JapanReadinessKind
{
    /// <summary>No verified activation record: Japan detectors are not part of detection. Not proof the user never enabled it.</summary>
    NotEnabled,

    /// <summary>An intact activation and an authenticated Off choice.</summary>
    DisabledByUser,

    /// <summary>An intact activation and an authenticated On choice.</summary>
    EnabledConfigured,

    /// <summary>An intact activation and a choice record that cannot be used as a user choice: the existing default (on) applies.</summary>
    EnabledDefaultChoiceUnverified,

    /// <summary>The activation record cannot be verified: Japan stays off, and this is not a choice the user made.</summary>
    ActivationUnverified,

    /// <summary>The state could not be read (or the facts are inconsistent): nothing is shown as ready.</summary>
    Unknown,
}

internal sealed record JapanReadinessPresentation(JapanReadinessKind Kind, string MenuText, string Detail);

internal static class JapanReadinessPresenter
{
    internal const string ScopeNote = "This line describes Japan detection only.";

    internal const string SettingsOnlyNote = "It reflects saved settings only; it does not show that detectors are running, that anything you copied was protected, or that a send is safe.";

    internal const string SharedFileNote =
        "Enablement records can be kept in a file shared with another country's setting; saving a new setting over a missing or damaged file replaces that file as a whole.";

    internal const string NotEnabledMenuText = "Japan Detection: Not Enabled";
    internal const string DisabledMenuText = "Japan Detection: Off (your setting)";
    internal const string ConfiguredMenuText = "Japan Detection: On (configured)";
    internal const string DefaultChoiceMenuText = "Japan Detection: On (saved setting unverified)";
    internal const string UnverifiedMenuText = "Japan Detection: Off (enablement record unverified)";
    internal const string UnknownMenuText = "Japan Detection: status cannot be determined";

    public static JapanReadinessPresentation Present(JapanReadinessSnapshot snapshot)
    {
        switch (snapshot.Gate)
        {
            case JpOptInGate.NotSelected:
                // Without a usable key every read is "cannot be verified", never Missing: that combination is inconsistent and is not shown as a state.
                if (snapshot.MasterKeyUnavailable) return Unknown();
                return new(JapanReadinessKind.NotEnabled, NotEnabledMenuText,
                    "No verified record shows that Japan detection was enabled, so Japan detectors are not part of detection. This is not proof that it was never enabled: "
                    + "a missing or replaced settings file looks the same. Enable it in Settings if you want it. " + ScopeNote);

            case JpOptInGate.Unverifiable:
                return new(JapanReadinessKind.ActivationUnverified, UnverifiedMenuText, UnverifiedDetail(snapshot));

            case JpOptInGate.OptedIn:
                // An intact activation cannot coexist with an unavailable key, and the choice is always read once the gate is open: anything else is inconsistent.
                if (snapshot.MasterKeyUnavailable || snapshot.Choice is not { } choice) return Unknown();
                return choice switch
                {
                    CountryChoiceState.Off => new(JapanReadinessKind.DisabledByUser, DisabledMenuText,
                        "Japan detection was enabled, and your saved setting turns it off. Japan detectors do not run while this setting is Off. " + ScopeNote),
                    CountryChoiceState.On => new(JapanReadinessKind.EnabledConfigured, ConfiguredMenuText,
                        "Japan detection is enabled and your saved setting is On. " + SettingsOnlyNote + " " + ScopeNote),
                    CountryChoiceState.Missing or CountryChoiceState.Corrupt or CountryChoiceState.Unauthenticated or CountryChoiceState.UnknownVersion =>
                        new(JapanReadinessKind.EnabledDefaultChoiceUnverified, DefaultChoiceMenuText, DefaultChoiceDetail(choice)),
                    _ => Unknown(),
                };

            default:
                return Unknown();
        }
    }

    /// <summary>The state could not be read: nothing earlier is left standing, and nothing is shown as ready.</summary>
    public static JapanReadinessPresentation Unknown() =>
        new(JapanReadinessKind.Unknown, UnknownMenuText, "The saved state of Japan detection could not be read just now. Do not assume it is on or off. " + ScopeNote);

    private static string DefaultChoiceDetail(CountryChoiceState choice)
    {
        string basis = choice switch
        {
            CountryChoiceState.Missing => "No saved Japan on/off setting was found, so the default (on) applies.",
            CountryChoiceState.UnknownVersion => "The saved Japan on/off setting was written by a newer version and cannot be read, so the default (on) applies.",
            _ => "The saved Japan on/off setting could not be verified, so the default (on) applies. It is not confirmed as your own choice.",
        };
        return "Japan detection is enabled. " + basis + " " + SettingsOnlyNote + " " + ScopeNote;
    }

    private static string UnverifiedDetail(JapanReadinessSnapshot snapshot)
    {
        // A save is refused when the key is unavailable or the record is of a newer version, so the shared-file note applies only to the other causes.
        if (snapshot.MasterKeyUnavailable)
            return "Saved settings are currently unavailable, so the Japan enablement record cannot be verified. Japan detection is off. This is not a choice you made. " + ScopeNote;
        if (snapshot.Activation == CountryChoiceState.UnknownVersion)
            return "The Japan enablement record was written by a newer version and cannot be changed here. Japan detection is off. This is not a choice you made. " + ScopeNote;
        return "The Japan enablement record could not be verified, so Japan detection is off. This is not a choice you made. Open Settings to enable it again. "
            + SharedFileNote + " " + ScopeNote;
    }
}
