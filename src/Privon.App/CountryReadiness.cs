using Privon.Storage;

namespace Privon.App;

/// <summary>A pack's names as its tray line and details write them (<see cref="Long"/> for the country, <see cref="Short"/> for the menu).</summary>
internal sealed record CountryNames(string Long, string Short)
{
    public string Korean => KoreanText.CountryName(Long);
}

internal enum CountryGate
{
    NotSelected,
    Unverifiable,
    OptedIn,
    Other,
}

internal enum CountryReadinessKind
{
    NotEnabled,
    DisabledByUser,
    EnabledConfigured,
    EnabledDefaultChoiceUnverified,
    ActivationUnverified,
    Unknown,
}

/// <summary>
/// 0.5.0 -- the one projection of a country pack's SAVED state onto its tray line, shared by the United Kingdom, Brazil, India, Canada and Australia lines (their
/// per-pack types keep their names). It reports what the two records say; it is not a statement that detectors are running, that anything copied was protected, or
/// that a send is safe. "Not enabled" means no verified activation record was found, which is not proof the pack was never enabled. It never changes a record.
/// </summary>
internal static class CountryReadiness
{
    public static string ScopeNote(CountryNames n) => Ui.T($"This line describes {n.Long} detection only.", $"이 줄은 {n.Korean} 검출만 설명합니다.");

    public static string SettingsOnlyNote => Ui.T(
        "It reflects saved settings only; it does not show that detectors are running, that anything you copied was protected, or that a send is safe.",
        "저장된 설정만 나타냅니다. 검출기가 동작 중이라거나, 복사한 것이 보호되었다거나, 전송이 안전하다는 뜻이 아닙니다.");

    public static string SharedFileNote => Ui.T(
        "Enablement records can be kept in a file shared with another country's setting; saving a new setting over a missing or damaged file replaces that file as a whole.",
        "사용 기록은 다른 나라 설정과 같은 파일에 저장될 수 있어, 파일이 없거나 손상된 상태에서 새로 저장하면 그 파일 전체가 바뀝니다.");

    public static string NotEnabledMenu(CountryNames n) => Ui.T($"{n.Short} Detection: Not Enabled", $"{n.Korean} 검출: 사용 안 함");

    public static string DisabledMenu(CountryNames n) => Ui.T($"{n.Short} Detection: Off (your setting)", $"{n.Korean} 검출: 꺼짐(사용자 설정)");

    public static string ConfiguredMenu(CountryNames n) => Ui.T($"{n.Short} Detection: On (configured)", $"{n.Korean} 검출: 켜짐(설정됨)");

    public static string DefaultChoiceMenu(CountryNames n) => Ui.T($"{n.Short} Detection: On (saved setting unverified)", $"{n.Korean} 검출: 켜짐(저장 설정 확인 불가)");

    public static string UnverifiedMenu(CountryNames n) => Ui.T($"{n.Short} Detection: Off (enablement record unverified)", $"{n.Korean} 검출: 꺼짐(사용 기록 확인 불가)");

    public static string UnknownMenu(CountryNames n) => Ui.T($"{n.Short} Detection: status cannot be determined", $"{n.Korean} 검출: 상태를 알 수 없음");

    public static (CountryReadinessKind Kind, string MenuText, string Detail) Present(
        CountryNames n, CountryGate gate, CountryChoiceState activation, CountryChoiceState? choice, bool masterKeyUnavailable)
    {
        switch (gate)
        {
            case CountryGate.NotSelected:
                // Without a usable key every read is "cannot be verified", never Missing: that combination is inconsistent and is not shown as a state.
                if (masterKeyUnavailable) return Unknown(n);
                return (CountryReadinessKind.NotEnabled, NotEnabledMenu(n), Ui.T(
                    $"No verified record shows that {n.Long} detection was enabled, so {n.Short} detectors are not part of detection. This is not proof that it was never enabled: "
                    + "a missing or replaced settings file looks the same. Enable it in Settings if you want it. ",
                    $"{n.Korean} 검출을 켠 확인된 기록이 없어 {n.Korean} 검출기는 검출에 포함되지 않습니다. 한 번도 켠 적이 없다는 증거는 아닙니다. "
                    + "설정 파일이 없거나 바뀌어도 같게 보입니다. 원하면 설정에서 켜세요. ") + ScopeNote(n));

            case CountryGate.Unverifiable:
                return (CountryReadinessKind.ActivationUnverified, UnverifiedMenu(n), UnverifiedDetail(n, activation, masterKeyUnavailable));

            case CountryGate.OptedIn:
                // An intact activation cannot coexist with an unavailable key, and the choice is always read once the gate is open: anything else is inconsistent.
                if (masterKeyUnavailable || choice is not { } saved) return Unknown(n);
                return saved switch
                {
                    CountryChoiceState.Off => (CountryReadinessKind.DisabledByUser, DisabledMenu(n), Ui.T(
                        $"{n.Long} detection was enabled, and your saved setting turns it off. {n.Short} detectors do not run while this setting is Off. ",
                        $"{n.Korean} 검출을 켠 뒤 저장 설정에서 껐습니다. 이 설정이 꺼져 있는 동안 {n.Korean} 검출기는 동작하지 않습니다. ") + ScopeNote(n)),
                    CountryChoiceState.On => (CountryReadinessKind.EnabledConfigured, ConfiguredMenu(n), Ui.T(
                        $"{n.Long} detection is enabled and your saved setting is On. ",
                        $"{n.Korean} 검출이 켜져 있고 저장 설정도 켜짐입니다. ") + SettingsOnlyNote + " " + ScopeNote(n)),
                    CountryChoiceState.Missing or CountryChoiceState.Corrupt or CountryChoiceState.Unauthenticated or CountryChoiceState.UnknownVersion =>
                        (CountryReadinessKind.EnabledDefaultChoiceUnverified, DefaultChoiceMenu(n), DefaultChoiceDetail(n, saved)),
                    _ => Unknown(n),
                };

            default:
                return Unknown(n);
        }
    }

    public static (CountryReadinessKind Kind, string MenuText, string Detail) Unknown(CountryNames n) =>
        (CountryReadinessKind.Unknown, UnknownMenu(n), Ui.T(
            $"The saved state of {n.Long} detection could not be read just now. Do not assume it is on or off. ",
            $"{n.Korean} 검출의 저장 상태를 지금 읽지 못했습니다. 켜짐이나 꺼짐으로 가정하지 마세요. ") + ScopeNote(n));

    private static string DefaultChoiceDetail(CountryNames n, CountryChoiceState choice)
    {
        string basis = choice switch
        {
            CountryChoiceState.Missing => Ui.T($"No saved {n.Long} on/off setting was found, so the default (on) applies.",
                                              $"저장된 {n.Korean} 켜기/끄기 설정이 없어 기본값(켜짐)이 적용됩니다."),
            CountryChoiceState.UnknownVersion => Ui.T($"The saved {n.Long} on/off setting was written by a newer version and cannot be read, so the default (on) applies.",
                                                     $"저장된 {n.Korean} 켜기/끄기 설정은 새 버전이 쓴 것이라 읽을 수 없어 기본값(켜짐)이 적용됩니다."),
            _ => Ui.T($"The saved {n.Long} on/off setting could not be verified, so the default (on) applies. It is not confirmed as your own choice.",
                      $"저장된 {n.Korean} 켜기/끄기 설정을 확인할 수 없어 기본값(켜짐)이 적용됩니다. 사용자의 선택으로 확인된 것이 아닙니다."),
        };
        return Ui.T($"{n.Long} detection is enabled. ", $"{n.Korean} 검출이 켜져 있습니다. ") + basis + " " + SettingsOnlyNote + " " + ScopeNote(n);
    }

    private static string UnverifiedDetail(CountryNames n, CountryChoiceState activation, bool masterKeyUnavailable)
    {
        // A save is refused when the key is unavailable or the record is of a newer version, so the shared-file note applies only to the other causes.
        if (masterKeyUnavailable)
            return Ui.T($"Saved settings are currently unavailable, so the {n.Long} enablement record cannot be verified. {n.Short} detection is off. This is not a choice you made. ",
                        $"지금 저장 설정을 쓸 수 없어 {n.Korean} 사용 기록을 확인할 수 없습니다. {n.Korean} 검출은 꺼져 있습니다. 사용자가 선택한 것이 아닙니다. ") + ScopeNote(n);
        if (activation == CountryChoiceState.UnknownVersion)
            return Ui.T($"The {n.Long} enablement record was written by a newer version and cannot be changed here. {n.Short} detection is off. This is not a choice you made. ",
                        $"{n.Korean} 사용 기록은 새 버전이 쓴 것이라 여기서 바꿀 수 없습니다. {n.Korean} 검출은 꺼져 있습니다. 사용자가 선택한 것이 아닙니다. ") + ScopeNote(n);
        return Ui.T($"The {n.Long} enablement record could not be verified, so {n.Short} detection is off. This is not a choice you made. Open Settings to enable it again. ",
                    $"{n.Korean} 사용 기록을 확인할 수 없어 {n.Korean} 검출은 꺼져 있습니다. 사용자가 선택한 것이 아닙니다. 설정에서 다시 켜세요. ")
            + SharedFileNote + " " + ScopeNote(n);
    }
}
