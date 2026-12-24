using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>
/// 0.5.0 -- connects the tray commands to <see cref="RestorationController"/> and <see cref="ProtectionPause"/>, and owns the one restore / undo window.
/// Controller work runs off the UI thread's continuation; everything that touches the tray or a window is posted back through the scheduler.
/// </summary>
internal sealed class RestorationUiCoordinator : IDisposable
{
    private readonly IRestorationTraySurface _tray;
    private readonly RestorationController _controller;
    private readonly ProtectionPause _pause;
    private readonly IDispatcherScheduler _scheduler;
    private readonly Func<IRestoreWindow> _windowFactory;
    private IRestoreWindow? _window;
    private bool _disposed;

    public RestorationUiCoordinator(
        IRestorationTraySurface tray, RestorationController controller, ProtectionPause pause, IDispatcherScheduler scheduler, Func<IRestoreWindow> windowFactory)
    {
        _tray = tray;
        _controller = controller;
        _pause = pause;
        _scheduler = scheduler;
        _windowFactory = windowFactory;

        _tray.RestoreRequested += OnRestore;
        _tray.UndoRequested += OnUndo;
        _tray.ProtectNameRequested += OnProtectName;
        _tray.ProtectAddressRequested += OnProtectAddress;
        _tray.ForgetRequested += OnForget;
        _tray.PauseToggleRequested += OnPauseToggle;
        _pause.Changed += OnPauseChanged;
        _controller.SessionEnded += OnSessionEnded;
        _controller.Notice += OnNotice;
    }

    // A lock or an idle end must not leave values on the screen.
    private void OnSessionEnded(object? sender, EventArgs e) => _scheduler.Post(CloseWindow);

    /// <summary>The task of the command being handled, so a test can await it.</summary>
    internal Task LastCommand { get; private set; } = Task.CompletedTask;

    private void OnRestore(object? sender, EventArgs e) => _scheduler.Post(() => LastCommand = OpenRestoreAsync());

    private void OnUndo(object? sender, EventArgs e) => _scheduler.Post(OpenUndo);

    private void OnProtectName(object? sender, EventArgs e) => _scheduler.Post(() => LastCommand = ProtectAsync(UserValueKind.Name));

    private void OnProtectAddress(object? sender, EventArgs e) => _scheduler.Post(() => LastCommand = ProtectAsync(UserValueKind.Address));

    private void OnForget(object? sender, EventArgs e) => _scheduler.Post(() =>
    {
        CloseWindow();
        _controller.ForgetAll();
        _tray.ShowNotice(RestorationPresenter.Forgotten, warning: false);
    });

    private void OnPauseToggle(object? sender, EventArgs e) => _scheduler.Post(() =>
    {
        if (_pause.IsPaused) _pause.Resume();
        else _pause.Pause();
    });

    private void OnPauseChanged(object? sender, EventArgs e) => _scheduler.Post(() =>
    {
        if (!_disposed) _tray.SetPaused(_pause.IsPaused);
    });

    private void OnNotice(object? sender, RestorationNotice notice) => _scheduler.Post(() =>
    {
        if (!_disposed) _tray.ShowNotice(RestorationPresenter.Notice(notice), warning: notice == RestorationNotice.CopyMayRemain);
    });

    private async Task ProtectAsync(UserValueKind kind)
    {
        RestorationResult result;
        try { result = await _controller.ProtectCopiedValueAsync(kind).ConfigureAwait(false); }
        catch { result = RestorationResult.ClipboardUnavailable; }

        _scheduler.Post(() =>
        {
            if (_disposed) return;
            _tray.ShowNotice(result == RestorationResult.Done ? RestorationPresenter.Added(kind) : RestorationPresenter.Status(result), warning: false);
        });
    }

    private async Task OpenRestoreAsync()
    {
        CloseWindow();
        var window = Open();
        window.Show(new RestoreWindowModel(RestorationPresenter.RestoreTitle, string.Empty, [], null, ShowChoices: true, CanCopy: false, Ui.T("Copy restored text", "복원한 글 복사")));

        RestorationResult result;
        RestorePreview? preview = null;
        try { (result, preview) = await _controller.PreviewAsync().ConfigureAwait(false); }
        catch { result = RestorationResult.ClipboardUnavailable; }

        _scheduler.Post(() =>
        {
            if (_disposed || !ReferenceEquals(_window, window)) return;
            if (preview is null)
            {
                window.SetStatus(RestorationPresenter.Status(result));
                return;
            }

            window.ChoicesChanged += (_, _) => window.Update(RestorationPresenter.Preview(_controller.Plan(preview.SourceText, window.Choices)));
            window.CopyRequested += (_, _) => LastCommand = CopyAsync(window, () => _controller.RestoreAsync(preview, window.Choices));
            window.Update(RestorationPresenter.Preview(_controller.Plan(preview.SourceText, window.Choices)));
        });
    }

    private void OpenUndo()
    {
        CloseWindow();
        var window = Open();
        window.CopyRequested += (_, _) => LastCommand = CopyAsync(window, _controller.UndoAsync);
        window.Show(RestorationPresenter.Undo());
    }

    private async Task CopyAsync(IRestoreWindow window, Func<Task<RestorationResult>> copy)
    {
        RestorationResult result;
        try { result = await copy().ConfigureAwait(false); }
        catch { result = RestorationResult.WriteFailed; }

        _scheduler.Post(() =>
        {
            if (!_disposed && ReferenceEquals(_window, window)) window.SetStatus(RestorationPresenter.Status(result));
        });
    }

    private IRestoreWindow Open()
    {
        var window = _windowFactory();
        _window = window;
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window)) _window = null;
        };
        return window;
    }

    private void CloseWindow()
    {
        var window = _window;
        _window = null;
        window?.Close();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tray.RestoreRequested -= OnRestore;
        _tray.UndoRequested -= OnUndo;
        _tray.ProtectNameRequested -= OnProtectName;
        _tray.ProtectAddressRequested -= OnProtectAddress;
        _tray.ForgetRequested -= OnForget;
        _tray.PauseToggleRequested -= OnPauseToggle;
        _pause.Changed -= OnPauseChanged;
        _controller.Notice -= OnNotice;
        _controller.SessionEnded -= OnSessionEnded;
        CloseWindow();
    }
}
