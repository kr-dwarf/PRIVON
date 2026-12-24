namespace Privon.App;

/// <summary>0.5.0 -- the tray commands for restoration and pause. A separate surface, like the status and readiness lines.</summary>
internal interface IRestorationTraySurface
{
    event EventHandler? RestoreRequested;

    event EventHandler? UndoRequested;

    event EventHandler? ProtectNameRequested;

    event EventHandler? ProtectAddressRequested;

    event EventHandler? ForgetRequested;

    event EventHandler? PauseToggleRequested;

    void SetPaused(bool paused);

    /// <summary>A notification the user should see; <paramref name="warning"/> marks one about values that may still be exposed.</summary>
    void ShowNotice(string message, bool warning);
}
