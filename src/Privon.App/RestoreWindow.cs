using System.Windows;
using System.Windows.Controls;
using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>
/// 0.5.0 -- the restore / undo window. It is activated, because original values are written only while PRIVON's own window is in front. It stays open after a copy:
/// closing it would hand the focus back to the previous app, which may be a supported AI app.
/// </summary>
internal sealed class RestoreWindow : Window, IRestoreWindow
{
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly System.Windows.Controls.ListBox _lines = new() { MaxHeight = 160, Margin = new Thickness(0, 0, 0, 8) };
    private readonly System.Windows.Controls.CheckBox _linksAndCode = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly System.Windows.Controls.CheckBox _level3 = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly System.Windows.Controls.TextBox _result = new()
    {
        IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, MinHeight = 80, MaxHeight = 220,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsUndoEnabled = false,
    };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 8) };
    private readonly System.Windows.Controls.Button _copy = new() { Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 0), IsDefault = false };
    private readonly System.Windows.Controls.Button _close = new() { Padding = new Thickness(12, 6, 12, 6), IsCancel = true };

    public RestoreWindow()
    {
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;

        _linksAndCode.Content = Ui.T("Also fill tokens inside links and code", "링크와 코드 안의 표시도 채우기");
        _level3.Content = Ui.T("Also fill Level 3 values (card, ID numbers, secrets)", "3등급 값도 채우기(카드, 신분 번호, 비밀정보)");
        _close.Content = Ui.T("Close", "닫기");
        _linksAndCode.Click += (_, _) => ChoicesChanged?.Invoke(this, EventArgs.Empty);
        _level3.Click += (_, _) => ChoicesChanged?.Invoke(this, EventArgs.Empty);
        _copy.Click += (_, _) => CopyRequested?.Invoke(this, EventArgs.Empty);
        _close.Click += (_, _) => Close();

        var buttons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        buttons.Children.Add(_copy);
        buttons.Children.Add(_close);

        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(_message);
        panel.Children.Add(_lines);
        panel.Children.Add(_linksAndCode);
        panel.Children.Add(_level3);
        panel.Children.Add(_result);
        panel.Children.Add(_status);
        panel.Children.Add(buttons);
        Content = panel;

        base.Closed += (_, _) =>
        {
            _result.Clear();
            _lines.Items.Clear();
            Closed?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? ChoicesChanged;

    public event EventHandler? CopyRequested;

    public new event EventHandler? Closed;

    public RestoreOptions Choices => new(IncludeLinksAndCode: _linksAndCode.IsChecked == true, IncludeLevel3: _level3.IsChecked == true);

    public void Show(RestoreWindowModel model)
    {
        Update(model);
        base.Show();
        Activate();
    }

    public void Update(RestoreWindowModel model)
    {
        Title = model.Title;
        _message.Text = model.Message;
        _lines.Items.Clear();
        foreach (var line in model.Lines) _lines.Items.Add(line);
        _lines.Visibility = model.Lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        var choices = model.ShowChoices ? Visibility.Visible : Visibility.Collapsed;
        _linksAndCode.Visibility = choices;
        _level3.Visibility = choices;
        _result.Text = model.ResultText ?? string.Empty;
        _result.Visibility = model.ResultText is null ? Visibility.Collapsed : Visibility.Visible;
        _copy.Content = model.CopyLabel;
        _copy.IsEnabled = model.CanCopy;
        _status.Text = string.Empty;
    }

    public void SetStatus(string status) => _status.Text = status;
}
