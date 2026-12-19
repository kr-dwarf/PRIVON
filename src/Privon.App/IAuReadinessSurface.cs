namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The narrow, optional capability a tray surface adds to show the Australia pack's saved-state line (menu text and tooltip only).
// TRUTH: A surface that does not implement it simply shows no Australia line. It carries no balloon, no click action and no protection status.
// DO_NOT: Use it to raise a notification, to open anything, or to carry the protection status, the U.S. readiness line or the Japan line (those have their own surfaces).
// NAVIGATE: PrivonAppUiBridge (the only caller), WinFormsTrayIconSurface (the production implementation), AuReadinessPresenter (what is shown).
internal interface IAuReadinessSurface
{
    /// <summary>Raised on the UI thread when the tray menu is about to be shown, so the line can be re-read before the user sees it.</summary>
    event EventHandler? AuReadinessRefreshRequested;

    /// <summary>Sets the Australia menu line (menu text and tooltip only). Called on the UI thread.</summary>
    void SetAuReadiness(AuReadinessPresentation presentation);
}
