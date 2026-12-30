using Privon.App;
using Privon.Detection.Restoration;

namespace Privon.App.Tests;

// 0.6.0 (docs/lifetime.md §5, T-S1) -- the tray commands and the one lifetime window, over fakes. Synthetic values only.
public sealed class LifetimeUiCoordinatorTests
{
    private sealed class FakeTray : ILifetimeTraySurface
    {
        public event EventHandler? LifetimeRequested;
        public event EventHandler? ReplaceClipboardRequested;
        public readonly List<(string Message, bool Warning)> Notices = [];
        public void ShowNotice(string message, bool warning) => Notices.Add((message, warning));
        public void Open() => LifetimeRequested?.Invoke(this, EventArgs.Empty);
        public void Replace() => ReplaceClipboardRequested?.Invoke(this, EventArgs.Empty);
    }

    private sealed class FakeWindow : ILifetimeWindow
    {
        public event EventHandler? Closed;
        public event EventHandler<LifetimeSettings>? SettingsChosen;
        public event EventHandler? ReplaceClipboardRequested;
        public event EventHandler? ForgetSessionRequested;
        public event EventHandler? OpenClipboardSettingsRequested;
        public event EventHandler<IReadOnlyList<string>>? DeleteCopyRecordsRequested;
        public int Shown;
        public LifetimeViewState? State;
        public void Show() => Shown++;
        public void Activate() { }
        public void Close() => Closed?.Invoke(this, EventArgs.Empty);
        public void Render(LifetimeViewState state) => State = state;
        public void Choose(LifetimeSettings chosen) => SettingsChosen?.Invoke(this, chosen);
        public void Forget() => ForgetSessionRequested?.Invoke(this, EventArgs.Empty);
        public void Delete(params string[] ids) => DeleteCopyRecordsRequested?.Invoke(this, ids);
        public void Unused() { ReplaceClipboardRequested?.Invoke(this, EventArgs.Empty); OpenClipboardSettingsRequested?.Invoke(this, EventArgs.Empty); }
    }

    private sealed class Rig
    {
        public readonly FakeTray Tray = new();
        public readonly List<FakeWindow> Windows = [];
        public LifetimeSettings Settings = LifetimeSettings.Default;
        public CleanupResult Cleanup = CleanupResult.Replaced;
        public int Forgotten;
        public readonly List<string> Deleted = [];
        public bool SaveFails;
        public bool HoldsCopy;
        public bool Confirm = true;
        public int Confirmations;
        public uint Sequence = 42;
        public readonly List<uint> Replaced = [];

        public Rig()
        {
            var actions = new LifetimeActions(
                () => Settings,
                chosen => { if (SaveFails) throw new IOException(); Settings = chosen; },
                () => new SessionSummary(2, 0, 0, TimeSpan.FromHours(3), null),
                () => null,
                () => true,
                () => [new CopyRecordLine("a", "C:\\work", "C:\\copy", new DateTime(2026, 12, 1))],
                ids => Deleted.AddRange(ids),
                asked => { Replaced.Add(asked); return Task.FromResult(Cleanup); },
                () => { Confirmations++; Sequence++; return Confirm; },
                () => Sequence,
                () => Forgotten++,
                () => { },
                () => HoldsCopy);
            _ = new LifetimeUiCoordinator(Tray, actions, reminder: null, new FakeDispatcherScheduler { RunSynchronously = true }, () => { var window = new FakeWindow(); Windows.Add(window); return window; });
        }
    }

    [Fact]
    public void TheMenuOpensOneWindow_WithTheStateAndTheChoices()
    {
        var rig = new Rig();
        rig.Tray.Open();
        rig.Tray.Open();

        var window = Assert.Single(rig.Windows);
        Assert.Equal(1, window.Shown);
        Assert.Equal(LifetimeSettings.Default, window.State!.Settings);
        Assert.Contains(window.State.Remaining, line => line.Contains('2'));
        Assert.Single(window.State.Copies);
    }

    // Review I-3: while a copy of original values may be on the clipboard, the screen says so, whatever the last check showed.
    [Fact]
    public void ARestoredCopyOnTheClipboardIsSaid()
    {
        var rig = new Rig { HoldsCopy = true };
        rig.Tray.Open();

        var first = rig.Windows[0].State!.Remaining[0];
        Assert.Contains("original", first, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("protected text", first);
    }

    [Fact]
    public void ChoicesForgettingAndDeletingRecordsReachTheApp()
    {
        var rig = new Rig();
        rig.Tray.Open();
        var window = rig.Windows[0];

        window.Choose(new LifetimeSettings(8, 30, 2, true));
        window.Forget();
        window.Delete("a");

        Assert.Equal(new LifetimeSettings(8, 30, 2, true), rig.Settings);
        Assert.Equal(1, rig.Forgotten);
        Assert.Equal(["a"], rig.Deleted);
    }

    [Fact]
    public void AFailedSaveIsSaid_NotHidden()
    {
        var rig = new Rig { SaveFails = true };
        rig.Tray.Open();
        rig.Windows[0].Choose(new LifetimeSettings(8, 30, null, false));

        Assert.Equal(LifetimeSettings.Default, rig.Windows[0].State!.Settings);
        Assert.NotEqual(string.Empty, rig.Windows[0].State!.Notice);
    }

    [Theory]
    [InlineData((int)CleanupResult.Replaced, false)]
    [InlineData((int)CleanupResult.NothingToProtect, false)]
    [InlineData((int)CleanupResult.WriteFailed, true)]
    [InlineData((int)CleanupResult.ClipboardUnavailable, true)]
    [InlineData((int)CleanupResult.Unconfirmed, true)]
    [InlineData((int)CleanupResult.ReplacedWithoutUndo, true)]
    [InlineData((int)CleanupResult.TooLongToUndo, false)]
    public void TheCleanUpFromTheTraySaysWhatHappened(int result, bool warning)
    {
        var rig = new Rig { Cleanup = (CleanupResult)result };
        rig.Tray.Replace();

        var notice = Assert.Single(rig.Tray.Notices);
        Assert.Equal(warning, notice.Warning);
        Assert.Equal(LifetimePresenter.Cleanup((CleanupResult)result), notice.Message);
    }

    // 0.6.0: formats and pictures are lost by the replacement, so it is said -- and can be refused -- before anything is read or changed.
    [Fact]
    public void TheReplacementIsAskedAboutFirst_AndADeclineDoesNothing()
    {
        var rig = new Rig { Confirm = false };

        rig.Tray.Replace();

        Assert.Equal(1, rig.Confirmations);
        Assert.Empty(rig.Replaced);
        Assert.Empty(rig.Tray.Notices);
    }

    [Fact]
    public void AConfirmedReplacementIsAboutWhatWasThereWhenItWasAskedFor()
    {
        var rig = new Rig();

        rig.Tray.Replace();

        Assert.Equal(42u, Assert.Single(rig.Replaced));   // the sequence before the question, not after it
        Assert.Single(rig.Tray.Notices);
    }
}
