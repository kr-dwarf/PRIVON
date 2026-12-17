namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The narrow, optional capability a tray surface adds to show the India pack's saved-state line (menu text and tooltip only).
// TRUTH: A surface that does not implement it simply shows no India line. It carries no balloon, no click action and no protection status.
// DO_NOT: Use it to raise a notification, to open anything, or to carry the protection status, the U.S. readiness line or the Japan line (those have their own surfaces).
// NAVIGATE: PrivonAppUiBridge (the only caller), WinFormsTrayIconSurface (the production implementation), InReadinessPresenter (what is shown).
internal interface IInReadinessSurface
{
    /// <summary>Raised on the UI thread when the tray menu is about to be shown, so the line can be re-read before the user sees it.</summary>
    event EventHandler? InReadinessRefreshRequested;

    /// <summary>Sets the India menu line (menu text and tooltip only). Called on the UI thread.</summary>
    void SetInReadiness(InReadinessPresentation presentation);
}
