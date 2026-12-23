using Privon.App;

namespace Privon.App.Tests;

// Deterministic, shell-free double for ITrayIconSurface -- lets PrivonAppUiBridgeTests drive Exit
// and observe Show/Dispose lifecycle without ever constructing a real WinForms NotifyIcon (real
// tray rendering remains manual release QA, per Phase 3C STEP40 instruction). No mocking framework
// -- hand-written, matching every other Fake* in this project.
internal sealed class FakeTrayIconSurface : ITrayIconSurface, IProtectionStatusSurface, IUsReadinessSurface
{
    public int ShowCallCount { get; private set; }
    public int DisposeCallCount { get; private set; }
    public bool Disposed { get; private set; }

    /// <summary>Optional test hook invoked at the end of <see cref="Dispose"/> -- lets a test
    /// record cross-object shutdown ORDER without a mocking framework.</summary>
    public Action? OnDispose { get; set; }

    /// <summary>Phase 3C STEP40.2 -- when set, <see cref="Show"/> throws this instead of
    /// incrementing <see cref="ShowCallCount"/>, letting a test force
    /// <see cref="PrivonAppUiBridge.Start"/>'s own STARTUP_ROLLBACK path deterministically.</summary>
    public Exception? ThrowOnShow { get; set; }

    /// <summary>Phase 3C STEP40.2 -- number of currently-live subscribers, tracked explicitly so
    /// a test can prove <see cref="PrivonAppUiBridge"/>'s rollback/dispose path really removed its
    /// own subscription (rather than merely assuming a field-like event's default add/remove
    /// worked).</summary>
    public int ExitRequestedSubscriberCount { get; private set; }

    /// <summary>Phase 0.2I -- the auto-start toggle's own subscriber count, same reasoning as
    /// <see cref="ExitRequestedSubscriberCount"/>.</summary>
    public int AutoStartToggleRequestedSubscriberCount { get; private set; }

    /// <summary>PRIVON v0.2.1 Gate 3C -- the Settings menu item's own subscriber count, same
    /// reasoning as <see cref="ExitRequestedSubscriberCount"/>.</summary>
    public int SettingsRequestedSubscriberCount { get; private set; }

    /// <summary>Phase 0.2I -- every value <see cref="ITrayIconSurface.SetAutoStartChecked"/> was
    /// ever called with, in order, so a test can observe not just the FINAL checked state but the
    /// exact sequence (e.g. "queried once at Start, then re-queried once after a toggle attempt").
    /// </summary>
    public List<bool> AutoStartCheckedHistory { get; } = [];

    /// <summary>The most recent value passed to <see cref="ITrayIconSurface.SetAutoStartChecked"/>,
    /// or <see langword="null"/> if it was never called.</summary>
    public bool? CurrentAutoStartChecked => AutoStartCheckedHistory.Count > 0 ? AutoStartCheckedHistory[^1] : null;

    /// <summary>Gate 032-C2 -- number of times <see cref="ShowChromeReconnectNotification"/> was
    /// called, so a test can prove the reconnect notification fires AT MOST ONCE per process rather
    /// than merely asserting it fired at all.</summary>
    public int ShowChromeReconnectNotificationCallCount { get; private set; }

    /// <summary>Gate 032-C2 -- same reasoning as <see cref="ExitRequestedSubscriberCount"/>, for the
    /// new reconnect-notification click event.</summary>
    public int ChromeReconnectNotificationClickedSubscriberCount { get; private set; }

    /// <summary>Gate 032-C2 -- when set, <see cref="ShowChromeReconnectNotification"/> throws this
    /// instead of incrementing its own call count, letting a test prove the onboarding/notification
    /// branch is exception-contained and never prevents normal startup.</summary>
    public Exception? ThrowOnShowChromeReconnectNotification { get; set; }

    private EventHandler? _exitRequested;
    private EventHandler? _autoStartToggleRequested;
    private EventHandler? _settingsRequested;
    private EventHandler? _chromeReconnectNotificationClicked;

    public event EventHandler? ExitRequested
    {
        add { _exitRequested += value; ExitRequestedSubscriberCount++; }
        remove { _exitRequested -= value; ExitRequestedSubscriberCount--; }
    }

    public event EventHandler? AutoStartToggleRequested
    {
        add { _autoStartToggleRequested += value; AutoStartToggleRequestedSubscriberCount++; }
        remove { _autoStartToggleRequested -= value; AutoStartToggleRequestedSubscriberCount--; }
    }

    public event EventHandler? SettingsRequested
    {
        add { _settingsRequested += value; SettingsRequestedSubscriberCount++; }
        remove { _settingsRequested -= value; SettingsRequestedSubscriberCount--; }
    }

    public event EventHandler? ChromeReconnectNotificationClicked
    {
        add { _chromeReconnectNotificationClicked += value; ChromeReconnectNotificationClickedSubscriberCount++; }
        remove { _chromeReconnectNotificationClicked -= value; ChromeReconnectNotificationClickedSubscriberCount--; }
    }

    public void Show()
    {
        if (ThrowOnShow is { } ex) throw ex;
        ShowCallCount++;
    }

    public void SetAutoStartChecked(bool isChecked) => AutoStartCheckedHistory.Add(isChecked);

    public List<AutoStartState> AutoStartStateHistory { get; } = [];

    public List<AutoStartState> AutoStartPathNotifications { get; } = [];

    public void SetAutoStartState(AutoStartState state) => AutoStartStateHistory.Add(state);

    public void ShowAutoStartPathNotification(AutoStartState state) => AutoStartPathNotifications.Add(state);

    /// <summary>Every protection status the bridge displayed, in order, with whether a warning notification was requested.
    /// Additive: the shipped bridge never calls it.</summary>
    public List<(ProtectionStatusPresentation Presentation, bool Notify)> ProtectionStatusHistory { get; } = [];

    /// <summary>When set, <see cref="SetProtectionStatus"/> throws it, to prove a display failure never reaches protection.</summary>
    public Exception? ThrowOnSetProtectionStatus { get; set; }

    public void SetProtectionStatus(ProtectionStatusPresentation presentation, bool notify)
    {
        if (ThrowOnSetProtectionStatus is { } ex) throw ex;
        lock (ProtectionStatusHistory) ProtectionStatusHistory.Add((presentation, notify));
    }

    /// <summary>Gate 032-C2 -- mirrors <see cref="Show"/>'s own ThrowOnShow pattern.</summary>
    // U.S. readiness line (explicit opt-in only)
    public List<UsReadinessPresentation> UsReadinessHistory { get; } = [];

    public UsReadinessPresentation? CurrentUsReadiness { get { lock (UsReadinessHistory) return UsReadinessHistory.Count > 0 ? UsReadinessHistory[^1] : null; } }

    public Exception? ThrowOnSetUsReadiness { get; set; }

    public int UsReadinessRefreshSubscriberCount { get; private set; }

    private EventHandler? _usReadinessRefreshRequested;

    public event EventHandler? UsReadinessRefreshRequested
    {
        add { _usReadinessRefreshRequested += value; UsReadinessRefreshSubscriberCount++; }
        remove { _usReadinessRefreshRequested -= value; UsReadinessRefreshSubscriberCount--; }
    }

    public void SetUsReadiness(UsReadinessPresentation presentation)
    {
        if (ThrowOnSetUsReadiness is { } ex) throw ex;
        lock (UsReadinessHistory) UsReadinessHistory.Add(presentation);
    }

    public void RaiseUsReadinessRefreshRequested() => _usReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);

    public void ShowChromeReconnectNotification()
    {
        if (ThrowOnShowChromeReconnectNotification is { } ex) throw ex;
        ShowChromeReconnectNotificationCallCount++;
    }

    /// <summary>Simulates the user choosing the tray's Exit command.</summary>
    public void RaiseExitRequested() => _exitRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Simulates the user clicking the auto-start toggle menu item.</summary>
    public void RaiseAutoStartToggleRequested() => _autoStartToggleRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Simulates the user choosing the tray's "Settings..." command.</summary>
    public void RaiseSettingsRequested() => _settingsRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Simulates the user clicking the Chrome reconnect notification.</summary>
    public void RaiseChromeReconnectNotificationClicked() => _chromeReconnectNotificationClicked?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        DisposeCallCount++;
        Disposed = true;
        OnDispose?.Invoke();
    }
}
