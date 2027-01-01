using System.Windows;
using System.Windows.Controls;

namespace Privon.App;

/// <summary>0.6.0 -- "what remains, and how long": the state of each place a value can be, the lifetime choices and the user's own clean-up commands. It
/// shows no value.</summary>
internal sealed class LifetimeWindow : Window, ILifetimeWindow
{
    private readonly TextBlock _remaining = Text();
    private readonly System.Windows.Controls.ComboBox _sessionLimit = new() { Width = 140 };
    private readonly System.Windows.Controls.ComboBox _restoreCopy = new() { Width = 140 };
    private readonly System.Windows.Controls.CheckBox _remind = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly System.Windows.Controls.ComboBox _remindAfter = new() { Width = 140 };
    private readonly System.Windows.Controls.CheckBox _outside = new() { Margin = new Thickness(0, 8, 0, 0) };
    private readonly System.Windows.Controls.ListBox _copies = new() { MaxHeight = 120, SelectionMode = System.Windows.Controls.SelectionMode.Extended };
    private readonly System.Windows.Controls.Button _deleteCopies = Button();
    private readonly TextBlock _notice = Text();
    private bool _rendering;

    public LifetimeWindow()
    {
        Width = 560;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 760;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Title = Ui.T("PRIVON — What remains, and how long", "PRIVON — 남아 있는 것과 수명");

        foreach (var hours in LifetimeSettings.SessionLimitChoices) _sessionLimit.Items.Add(Ui.T($"{hours} hours", $"{hours}시간"));
        foreach (var seconds in LifetimeSettings.RestoreCopyChoices) _restoreCopy.Items.Add(Ui.T($"{seconds} seconds", $"{seconds}초"));
        foreach (var minutes in LifetimeSettings.ReminderChoices) _remindAfter.Items.Add(Ui.T($"{minutes} minutes", $"{minutes}분"));

        _remind.Content = Wrapped(Ui.T("Remind me when an original is left on the clipboard (a notice only; nothing is changed)",
            "클립보드에 원문이 남으면 알림 (알리기만 하고 바꾸지 않음)"));
        _outside.Content = Wrapped(Ui.T("Also check copies made outside AI apps: the clipboard text is read once, at the reminder time",
            "AI 앱 밖에서 복사한 글도 확인: 알림 시각에 클립보드 글을 한 번 읽음"));

        _sessionLimit.SelectionChanged += (_, _) => Choose();
        _restoreCopy.SelectionChanged += (_, _) => Choose();
        _remindAfter.SelectionChanged += (_, _) => Choose();
        _remind.Click += (_, _) => Choose();
        _outside.Click += (_, _) => Choose();

        var replace = Button(Ui.T("Replace the clipboard with protected text", "클립보드를 보호본으로 바꾸기"));
        replace.Click += (_, _) => ReplaceClipboardRequested?.Invoke(this, EventArgs.Empty);
        var forget = Button(Ui.T("Forget session values now", "세션 값 지금 지우기"));
        forget.Click += (_, _) => ForgetSessionRequested?.Invoke(this, EventArgs.Empty);
        var settings = Button(Ui.T("Open Windows clipboard settings", "Windows 클립보드 설정 열기"));
        settings.Click += (_, _) => OpenClipboardSettingsRequested?.Invoke(this, EventArgs.Empty);
        _deleteCopies.Content = Ui.T("Delete the selected records", "선택한 기록 지우기");
        _deleteCopies.Click += (_, _) =>
        {
            var ids = _copies.SelectedItems.OfType<ListBoxItem>().Select(item => (string)item.Tag).ToList();
            if (ids.Count > 0) DeleteCopyRecordsRequested?.Invoke(this, ids);
        };

        var panel = new StackPanel { Margin = new Thickness(16) };
        // 0.6.1 -- the two commands stay at the very top: the decision prompt is topmost in the middle of the screen, where this window also opens, and it used
        // to cover "Forget session values now" while a decision was waiting.
        panel.Children.Add(Row(replace, forget));
        panel.Children.Add(Header(Ui.T("What remains now", "지금 남아 있는 것")));
        panel.Children.Add(_remaining);
        panel.Children.Add(Row(settings));

        panel.Children.Add(Header(Ui.T("How long", "수명")));
        panel.Children.Add(Labelled(Ui.T("End a session at the latest after", "세션은 늦어도 이 시간 뒤 끝냄"), _sessionLimit));
        panel.Children.Add(Labelled(Ui.T("Take a restored copy back after", "복원본은 이 시간 뒤 회수"), _restoreCopy));
        panel.Children.Add(_remind);
        panel.Children.Add(Labelled(Ui.T("Remind after", "알림까지"), _remindAfter));
        panel.Children.Add(_outside);

        panel.Children.Add(Header(Ui.T("Records of protected copies", "보호 사본 기록")));
        panel.Children.Add(Wrapped(Ui.T("Deleting a record deletes nothing else. Without it, that copy can no longer be exported with its values.",
            "기록을 지워도 다른 것은 지우지 않습니다. 기록이 없으면 그 사본은 값을 되돌려 내보낼 수 없습니다.")));
        panel.Children.Add(_copies);
        panel.Children.Add(Row(_deleteCopies));
        panel.Children.Add(_notice);

        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        base.Closed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
    }

    public new event EventHandler? Closed;

    public event EventHandler<LifetimeSettings>? SettingsChosen;

    public event EventHandler? ReplaceClipboardRequested;

    public event EventHandler? ForgetSessionRequested;

    public event EventHandler? OpenClipboardSettingsRequested;

    public event EventHandler<IReadOnlyList<string>>? DeleteCopyRecordsRequested;

    void ILifetimeWindow.Show() => base.Show();

    void ILifetimeWindow.Activate() => Activate();

    void ILifetimeWindow.Close() => base.Close();

    public void Render(LifetimeViewState state)
    {
        _rendering = true;
        try
        {
            _remaining.Text = string.Join(Environment.NewLine, state.Remaining);
            _sessionLimit.SelectedIndex = IndexOf(LifetimeSettings.SessionLimitChoices, state.Settings.SessionLimitHours);
            _restoreCopy.SelectedIndex = IndexOf(LifetimeSettings.RestoreCopyChoices, state.Settings.RestoreCopySeconds);
            _remind.IsChecked = state.Settings.ReminderMinutes is not null;
            _remindAfter.SelectedIndex = IndexOf(LifetimeSettings.ReminderChoices, state.Settings.ReminderMinutes ?? LifetimeSettings.DefaultReminderMinutes);
            _outside.IsChecked = state.Settings.CheckCopiesOutsideAiApps;
            _remindAfter.IsEnabled = _outside.IsEnabled = state.Settings.ReminderMinutes is not null;
            _copies.Items.Clear();
            foreach (var copy in state.Copies)
                _copies.Items.Add(new ListBoxItem { Tag = copy.Id, Content = $"{copy.Saved:yyyy-MM-dd}  {copy.SourceRoot}  →  {copy.CopyRoot}" });
            _deleteCopies.IsEnabled = state.Copies.Count > 0;
            _notice.Text = state.Notice;
        }
        finally
        {
            _rendering = false;
        }
    }

    private void Choose()
    {
        if (_rendering || _sessionLimit.SelectedIndex < 0 || _restoreCopy.SelectedIndex < 0 || _remindAfter.SelectedIndex < 0) return;
        bool remind = _remind.IsChecked == true;
        SettingsChosen?.Invoke(this, new LifetimeSettings(
            LifetimeSettings.SessionLimitChoices[_sessionLimit.SelectedIndex],
            LifetimeSettings.RestoreCopyChoices[_restoreCopy.SelectedIndex],
            remind ? LifetimeSettings.ReminderChoices[_remindAfter.SelectedIndex] : null,
            remind && _outside.IsChecked == true));
    }

    private static int IndexOf(IReadOnlyList<int> choices, int value)
    {
        for (int i = 0; i < choices.Count; i++)
            if (choices[i] == value) return i;
        return -1;
    }

    private static TextBlock Text() => new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };

    private static TextBlock Wrapped(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap };

    private static TextBlock Header(string text) => new() { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 4) };

    private static System.Windows.Controls.Button Button(string? text = null) => new() { Content = text, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };

    private static StackPanel Row(params UIElement[] children)
    {
        var row = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        foreach (var child in children) row.Children.Add(child);
        return row;
    }

    private static StackPanel Labelled(string label, UIElement control)
    {
        var row = Row(new TextBlock { Text = label, Width = 300, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, control);
        return row;
    }
}
