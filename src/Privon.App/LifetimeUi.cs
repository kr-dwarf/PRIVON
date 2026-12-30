using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>0.6.0 -- the tray commands of the lifetime screen. A separate surface, like the restoration commands.</summary>
internal interface ILifetimeTraySurface
{
    event EventHandler? LifetimeRequested;

    event EventHandler? ReplaceClipboardRequested;

    void ShowNotice(string message, bool warning);
}

/// <summary>A record of a protected copy as the screen lists it: the two folders and when it was made.</summary>
internal sealed record CopyRecordLine(string Id, string SourceRoot, string CopyRoot, DateTime Saved);

internal sealed record LifetimeViewState(IReadOnlyList<string> Remaining, LifetimeSettings Settings, IReadOnlyList<CopyRecordLine> Copies, string Notice);

internal interface ILifetimeWindow
{
    event EventHandler? Closed;

    event EventHandler<LifetimeSettings>? SettingsChosen;

    event EventHandler? ReplaceClipboardRequested;

    event EventHandler? ForgetSessionRequested;

    event EventHandler? OpenClipboardSettingsRequested;

    /// <summary>The records to delete. Only PRIVON's records: no copy folder or file is touched.</summary>
    event EventHandler<IReadOnlyList<string>>? DeleteCopyRecordsRequested;

    void Show();

    void Activate();

    void Close();

    void Render(LifetimeViewState state);
}

/// <summary>What the lifetime screen and its commands need from the running app.</summary>
internal sealed record LifetimeActions(
    Func<LifetimeSettings> Settings,
    Action<LifetimeSettings> Save,
    Func<SessionSummary> Session,
    Func<ClipboardProtectionStatus?> Status,
    Func<bool> CoversSuspend,
    Func<IReadOnlyList<CopyRecordLine>> Copies,
    Action<IReadOnlyList<string>> DeleteCopies,
    Func<uint, Task<CleanupResult>> ReplaceClipboard,
    Func<bool> ConfirmReplace,
    Func<uint> ClipboardSequence,
    Action ForgetSession,
    Action OpenClipboardSettings,
    Func<bool> HoldsCopy);

/// <summary>Connects the tray commands, the reminder and the one lifetime window to the app. Everything runs on the UI thread.</summary>
internal sealed class LifetimeUiCoordinator : IDisposable
{
    private readonly ILifetimeTraySurface _tray;
    private readonly LifetimeActions _actions;
    private readonly ResidualReminder? _reminder;
    private readonly IDispatcherScheduler _scheduler;
    private readonly Func<ILifetimeWindow> _windowFactory;
    private ILifetimeWindow? _window;
    private bool _disposed;
    private bool _asking;

    public LifetimeUiCoordinator(
        ILifetimeTraySurface tray, LifetimeActions actions, ResidualReminder? reminder, IDispatcherScheduler scheduler, Func<ILifetimeWindow> windowFactory)
    {
        ArgumentNullException.ThrowIfNull(tray);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(windowFactory);
        _tray = tray;
        _actions = actions;
        _reminder = reminder;
        _scheduler = scheduler;
        _windowFactory = windowFactory;

        _tray.LifetimeRequested += OnOpen;
        _tray.ReplaceClipboardRequested += OnReplaceFromTray;
        if (_reminder is not null) _reminder.Due += OnReminderDue;
    }

    private void OnReminderDue(object? sender, ReminderKind kind) => _scheduler.Post(() =>
    {
        if (!_disposed) _tray.ShowNotice(LifetimePresenter.Reminder(kind), warning: true);
    });

    /// <summary>Opens the window, or brings the open one forward (the tray command and the settings window's "Lifetime" group).</summary>
    public void Open() => OnOpen(this, EventArgs.Empty);

    private void OnOpen(object? sender, EventArgs e)
    {
        if (_disposed) return;
        if (_window is not null)
        {
            Render(string.Empty);
            _window.Activate();
            return;
        }

        var window = _windowFactory();
        _window = window;
        window.Closed += (_, _) => { if (ReferenceEquals(_window, window)) _window = null; };
        window.SettingsChosen += (_, chosen) => Guard(() =>
        {
            _actions.Save(chosen);
            Render(Ui.T("Saved.", "저장했습니다."));
        }, Ui.T("The choice could not be saved.", "저장하지 못했습니다."));
        window.ForgetSessionRequested += (_, _) => Guard(() =>
        {
            _actions.ForgetSession();
            Render(RestorationPresenter.Forgotten);
        }, string.Empty);
        window.OpenClipboardSettingsRequested += (_, _) => Guard(_actions.OpenClipboardSettings,
            Ui.T("Windows settings could not be opened.", "Windows 설정을 열지 못했습니다."));
        window.DeleteCopyRecordsRequested += (_, ids) => Guard(() =>
        {
            _actions.DeleteCopies(ids);
            Render(Ui.T("The records were deleted. No folder or file was touched.", "기록을 지웠습니다. 폴더와 파일은 건드리지 않았습니다."));
        }, Ui.T("The records could not be deleted.", "기록을 지우지 못했습니다."));
        window.ReplaceClipboardRequested += async (_, _) =>
        {
            var result = await ReplaceAsync();
            if (result == CleanupResult.Cancelled) return;
            var message = LifetimePresenter.Cleanup(result);
            _scheduler.Post(() => Render(message));
        };

        Render(string.Empty);
        window.Show();
        window.Activate();
    }

    private async void OnReplaceFromTray(object? sender, EventArgs e)
    {
        if (_disposed) return;
        var result = await ReplaceAsync();
        if (result == CleanupResult.Cancelled) return;
        _scheduler.Post(() =>
        {
            if (!_disposed) _tray.ShowNotice(LifetimePresenter.Cleanup(result), warning: result is CleanupResult.WriteFailed or CleanupResult.ClipboardUnavailable
                or CleanupResult.ClipboardChanged or CleanupResult.Unconfirmed or CleanupResult.ReplacedWithoutUndo);
        });
    }

    private async Task<CleanupResult> ReplaceAsync()
    {
        try
        {
            if (_asking) return CleanupResult.Cancelled;   // one question at a time
            // what the user is asked about is what is there now, not what is there when they answer
            uint asked = _actions.ClipboardSequence();
            _asking = true;
            try
            {
                if (!_actions.ConfirmReplace()) return CleanupResult.Cancelled;
            }
            finally
            {
                _asking = false;
            }

            return await _actions.ReplaceClipboard(asked);
        }
        catch { return CleanupResult.WriteFailed; }
    }

    private void Guard(Action action, string failure)
    {
        if (_disposed) return;
        try { action(); }
        catch { Render(failure); }
    }

    private void Render(string notice)
    {
        if (_disposed || _window is not { } window) return;
        try
        {
            var copies = _actions.Copies();
            window.Render(new LifetimeViewState(
                LifetimePresenter.Remaining(_actions.Status(), _actions.Session(), copies.Count, _actions.CoversSuspend(), _actions.HoldsCopy()),
                _actions.Settings(), copies, notice));
        }
        catch
        {
            // a screen that cannot be filled in never affects protection
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tray.LifetimeRequested -= OnOpen;
        _tray.ReplaceClipboardRequested -= OnReplaceFromTray;
        if (_reminder is not null) _reminder.Due -= OnReminderDue;
        _window?.Close();
        _window = null;
    }
}
