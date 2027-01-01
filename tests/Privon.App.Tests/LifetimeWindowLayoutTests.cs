using System.Windows.Controls;
using Privon.App;

namespace Privon.App.Tests;

// 0.6.1 (060co4): the decision prompt is topmost in the middle of the screen and used to cover "Forget session values now" in this window, which opens in the
// same place. The commands therefore stay in the first row, above everything that makes the window tall. The window is built but never shown.
public sealed class LifetimeWindowLayoutTests
{
    [Fact]
    public void TheForgetCommandIsInTheFirstRow()
    {
        using var ui = new DispatcherAffineTestHost();

        var first = ui.Dispatcher.Invoke(() =>
        {
            var window = new LifetimeWindow();
            var panel = (StackPanel)((ScrollViewer)window.Content).Content;
            var row = (StackPanel)panel.Children[0];
            return row.Children.OfType<System.Windows.Controls.Button>().Select(button => (string)button.Content).ToArray();
        });

        Assert.Equal(2, first.Length);
        Assert.Contains(first, text => text == Ui.T("Forget session values now", "세션 값 지금 지우기"));
    }
}
