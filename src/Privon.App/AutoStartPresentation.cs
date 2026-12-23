namespace Privon.App;

/// <summary>PRIVON 0.4.9 -- the tray wording for each AutoStart state.</summary>
internal static class AutoStartPresentation
{
    private const string Item = "Launch at Windows Startup";

    internal static string MenuText(AutoStartState state) => state switch
    {
        AutoStartState.OtherCopy => Item + " (set to another copy - click to use this one)",
        AutoStartState.Stale => Item + " (old location - click to update)",
        AutoStartState.Foreign => Item + " (unavailable: startup entry not recognized)",
        AutoStartState.TemporaryLocation => Item + " (unavailable: extract PRIVON first)",
        _ => Item,
    };

    internal const string ChromeReconnectNotice = "Chrome connection needs updating. Open PRIVON to reconnect.";

    /// <summary>The text of the one startup notice. A second balloon replaces the first, so a Chrome reconnect notice raised just before is kept in front of it.</summary>
    internal static string? ComposeNotification(AutoStartState state, bool chromeReconnectShown) =>
        Notification(state) is not { } text ? null : chromeReconnectShown ? ChromeReconnectNotice + "\n" + text : text;

    internal static bool CanToggle(AutoStartState state) => state is not (AutoStartState.Foreign or AutoStartState.TemporaryLocation);

    internal static string? Notification(AutoStartState state) => state switch
    {
        AutoStartState.OtherCopy => "Windows starts a different copy of PRIVON at sign-in. To use this one, click Launch at Windows Startup in the tray menu.",
        AutoStartState.Stale => "PRIVON will not start with Windows: the registered file no longer exists. Click Launch at Windows Startup in the tray menu to update it.",
        _ => null,
    };
}
