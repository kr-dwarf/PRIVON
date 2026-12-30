using Privon.App;
using Privon.Detection.Restoration;
using Privon.Windows;

namespace Privon.App.Tests;

// 0.5.0 -- the tray commands and the restore window, over fakes. Synthetic values only.
public sealed class RestorationUiCoordinatorTests
{
    private sealed class ImmediateScheduler : IDispatcherScheduler
    {
        public void Post(Action action) => action();
    }

    private sealed class FakeTray : IRestorationTraySurface
    {
        public event EventHandler? RestoreRequested;
        public event EventHandler? UndoRequested;
        public event EventHandler? ProtectNameRequested;
        public event EventHandler? ProtectAddressRequested;
        public event EventHandler? ForgetRequested;
        public event EventHandler? PauseToggleRequested;
        public List<string> Notices { get; } = [];
        public bool Paused { get; private set; }

        public void SetPaused(bool paused) => Paused = paused;
        public void ShowNotice(string message, bool warning) => Notices.Add(message);
        public void Restore() => RestoreRequested?.Invoke(this, EventArgs.Empty);
        public void Undo() => UndoRequested?.Invoke(this, EventArgs.Empty);
        public void ProtectName() => ProtectNameRequested?.Invoke(this, EventArgs.Empty);
        public void ProtectAddress() => ProtectAddressRequested?.Invoke(this, EventArgs.Empty);
        public void Forget() => ForgetRequested?.Invoke(this, EventArgs.Empty);
        public void TogglePause() => PauseToggleRequested?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeWindow : IRestoreWindow
    {
        public event EventHandler? ChoicesChanged;
        public event EventHandler? CopyRequested;
        public event EventHandler? Closed;
        public RestoreOptions Choices { get; set; } = new();
        public RestoreWindowModel? Model { get; private set; }
        public string Status { get; private set; } = string.Empty;
        public bool IsClosed { get; private set; }

        public void Show(RestoreWindowModel model) => Model = model;
        public void Update(RestoreWindowModel model) => Model = model;
        public void SetStatus(string status) => Status = status;
        public void Close() { IsClosed = true; Closed?.Invoke(this, EventArgs.Empty); }
        public void Change(RestoreOptions choices) { Choices = choices; ChoicesChanged?.Invoke(this, EventArgs.Empty); }
        public void Copy() => CopyRequested?.Invoke(this, EventArgs.Empty);
    }

    private sealed class NoClipboard : IPrivateClipboard
    {
        public List<string> Written { get; } = [];

        public Task<ClipboardWriteResult> WriteAsync(ForegroundTargetSnapshot expectedTarget, uint expectedSequence, string text, Guid owner)
        {
            Written.Add(text);
            return Task.FromResult(ClipboardWriteResult.Success(expectedSequence + 1));
        }

        public Task<ClipboardWriteResult> WriteIfEmptyAsync(ForegroundTargetSnapshot expectedTarget, uint emptiedSequence, string text, Guid owner) =>
            Task.FromResult(ClipboardWriteResult.Failure(ClipboardWriteOutcome.SequenceChanged, mutated: false));

        public Task<PrivateCopyOutcome> ReplaceAsync(Guid? owner, string? replacementText) => Task.FromResult(PrivateCopyOutcome.NotOwned);
    }

    [Fact]
    public async Task RestoreShowsAPreview_FollowsTheChoices_AndCopiesOnlyWhenAsked()
    {
        var vault = new SessionVault(() => DateTimeOffset.UnixEpoch, () => "KRTWMB");
        var capture = new FakeForegroundTargetCapture { SnapshotToReturn = new(IsResolved: true, ProcessId: 999, ProcessName: "PRIVON") };
        var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: vault);
        var protectedText = processor.ProcessWithAutoProtect(capture.SnapshotToReturn, new ClipboardTextSnapshot(1, true, "card 4111 1111 1111 1111"));
        protectedText.WritePlan!.Confirmed!();
        var token = protectedText.WritePlan.ReplacementText;

        var read = new FakeClipboardReadTransport { NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(10, true, token)) };
        var clipboard = new NoClipboard();
        using var controller = new RestorationController(vault, new ClipboardOperationGate(), capture, read, clipboard, _ => { }, (_, _) => new TaskCompletionSource().Task, 999);
        using var pause = new ProtectionPause((_, _) => new TaskCompletionSource().Task);
        var tray = new FakeTray();
        var windows = new List<FakeWindow>();
        using var ui = new RestorationUiCoordinator(tray, controller, pause, new ImmediateScheduler(), () => { windows.Add(new FakeWindow()); return windows[^1]; });

        tray.Restore();
        await ui.LastCommand;
        var window = Assert.Single(windows);
        Assert.False(window.Model!.CanCopy);                 // Level 3 is not filled unless chosen
        Assert.Empty(clipboard.Written);

        window.Change(new RestoreOptions(IncludeLevel3: true));
        Assert.True(window.Model!.CanCopy);
        window.Copy();
        await ui.LastCommand;
        Assert.Equal("card 4111 1111 1111 1111", Assert.Single(clipboard.Written));
        Assert.False(window.IsClosed);                       // closing would give the focus back to the previous app
        Assert.NotEmpty(window.Status);

        tray.TogglePause();
        Assert.True(tray.Paused);
        tray.TogglePause();
        Assert.False(tray.Paused);

        vault.Clear();                                       // a lock closes the window
        Assert.True(window.IsClosed);

        tray.Forget();
        Assert.Single(tray.Notices);
        Assert.Equal(0, controller.Plan(token, new RestoreOptions(IncludeLevel3: true)).RestoredCount);
    }
}
