namespace Privon.App;

/// <summary>
/// PRIVON v0.2.1 Gate 3C -- the complete, always-authoritative snapshot <see cref="SettingsCoordinator"/>
/// hands to <see cref="ISettingsSurface.RenderState"/> every time the surface must reflect the
/// current persisted truth: on open, after every mutation attempt (success or failure), and on
/// reopen. SOURCE_OF_TRUTH (frozen for this Gate): the surface never derives or retains its own
/// competing copy of this state between renders -- it only ever displays whatever
/// <see cref="RenderState"/> was most recently called with.
///
/// <see cref="StatusMessage"/> is always a short, generic, non-content-bearing string (or
/// <see langword="null"/> when there is nothing to report) -- it NEVER includes the actual entered
/// PII value, matching the identical PRIVACY_UI discipline already established by
/// <see cref="DecisionPromptCoordinator.NeutralFailureMessage"/>.
/// </summary>
/// <summary>
/// What the United States control shows. <see cref="Enabled"/> is the EFFECTIVE state the detection scope will follow: only a verified, stored Off is
/// unchecked; a verified On, a missing record and every unverifiable record are checked (the pack stays active). <see cref="Basis"/> says which one it is,
/// so the surface can say when the shown value is only the safe default. <see cref="Editable"/> is false when a change could not be stored (the stored record
/// is of a newer version, or no usable key exists).
/// </summary>
internal sealed record UnitedStatesChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.UsProductIntegration.UsOptInGate Gate = Privon.UsProductIntegration.UsOptInGate.NotGated);

/// <summary>
/// What the Japan control shows (0.4.1). Same meaning as <see cref="UnitedStatesChoiceView"/>, with the Japan gate: <see cref="Enabled"/> is the effective
/// state (unchecked until an intact activation exists), <see cref="Basis"/> the stored country record, <see cref="Editable"/> whether a change could be stored.
/// </summary>
internal sealed record JapanChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.JpProductIntegration.JpOptInGate Gate);

/// <summary>What the United Kingdom, Brazil, India, Canada and Australia controls show, each with the meaning of <see cref="JapanChoiceView"/>.</summary>
internal interface IOptInPackView
{
    bool Enabled { get; }

    Privon.Storage.CountryChoiceState Basis { get; }

    bool Editable { get; }

    CountryGate PackGate { get; }
}

internal sealed record UkChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.UkProductIntegration.UkOptInGate Gate) : IOptInPackView
{
    public CountryGate PackGate => Gate switch
    {
        Privon.UkProductIntegration.UkOptInGate.NotSelected => CountryGate.NotSelected,
        Privon.UkProductIntegration.UkOptInGate.Unverifiable => CountryGate.Unverifiable,
        Privon.UkProductIntegration.UkOptInGate.OptedIn => CountryGate.OptedIn,
        _ => CountryGate.Other,
    };
}

internal sealed record BrChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.BrProductIntegration.BrOptInGate Gate) : IOptInPackView
{
    public CountryGate PackGate => Gate switch
    {
        Privon.BrProductIntegration.BrOptInGate.NotSelected => CountryGate.NotSelected,
        Privon.BrProductIntegration.BrOptInGate.Unverifiable => CountryGate.Unverifiable,
        Privon.BrProductIntegration.BrOptInGate.OptedIn => CountryGate.OptedIn,
        _ => CountryGate.Other,
    };
}

internal sealed record InChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.InProductIntegration.InOptInGate Gate) : IOptInPackView
{
    public CountryGate PackGate => Gate switch
    {
        Privon.InProductIntegration.InOptInGate.NotSelected => CountryGate.NotSelected,
        Privon.InProductIntegration.InOptInGate.Unverifiable => CountryGate.Unverifiable,
        Privon.InProductIntegration.InOptInGate.OptedIn => CountryGate.OptedIn,
        _ => CountryGate.Other,
    };
}

internal sealed record CaChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.CaProductIntegration.CaOptInGate Gate) : IOptInPackView
{
    public CountryGate PackGate => Gate switch
    {
        Privon.CaProductIntegration.CaOptInGate.NotSelected => CountryGate.NotSelected,
        Privon.CaProductIntegration.CaOptInGate.Unverifiable => CountryGate.Unverifiable,
        Privon.CaProductIntegration.CaOptInGate.OptedIn => CountryGate.OptedIn,
        _ => CountryGate.Other,
    };
}

internal sealed record AuChoiceView(
    bool Enabled, Privon.Storage.CountryChoiceState Basis, bool Editable, Privon.AuProductIntegration.AuOptInGate Gate) : IOptInPackView
{
    public CountryGate PackGate => Gate switch
    {
        Privon.AuProductIntegration.AuOptInGate.NotSelected => CountryGate.NotSelected,
        Privon.AuProductIntegration.AuOptInGate.Unverifiable => CountryGate.Unverifiable,
        Privon.AuProductIntegration.AuOptInGate.OptedIn => CountryGate.OptedIn,
        _ => CountryGate.Other,
    };
}

internal sealed record SettingsViewState(
    bool PhoneEnabled,
    bool EmailEnabled,
    IReadOnlyList<UserExceptionValue> Exceptions,
    bool MasterKeyUnavailable,
    string? StatusMessage,
    NativeMessagingRegistrationReadiness ChromeNativeMessagingReadiness = NativeMessagingRegistrationReadiness.Failed,
    NativeMessagingRegistrationReadiness EdgeNativeMessagingReadiness = NativeMessagingRegistrationReadiness.Failed,
    UnitedStatesChoiceView? UnitedStatesChoice = null,
    JapanChoiceView? JapanChoice = null,
    UkChoiceView? UkChoice = null,
    BrChoiceView? BrChoice = null,
    InChoiceView? InChoice = null,
    CaChoiceView? CaChoice = null,
    AuChoiceView? AuChoice = null,
    Privon.Detection.ReplacementLanguage? ReplacementLanguage = null,
    UiLanguage? UiLanguage = null);
