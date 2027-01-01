using System.Reflection;
using System.Windows.Controls;
using Privon.App;
using Privon.JpProductIntegration;
using Privon.Storage;

namespace Privon.App.Tests;

// PRIVON 0.4.1 (041-JP-WP01R). Turning Japan detection on does not re-check text copied before: the real Settings window says so in every state in which it shows
// the Japan control, and never shows the Japan control (or that sentence) when the composition offers none. Real WPF controls on an STA thread, never shown.
public sealed class JapanSettingsNoteTests
{
    private static TextBlock Note(SettingsWindow window) =>
        (TextBlock)typeof(SettingsWindow).GetField("_japanNote", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static CheckBox Box(SettingsWindow window) =>
        (CheckBox)typeof(SettingsWindow).GetField("_japanToggle", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static SettingsViewState State(JapanChoiceView? japan) => new(
        PhoneEnabled: true, EmailEnabled: true, Exceptions: [], MasterKeyUnavailable: false, StatusMessage: null, JapanChoice: japan);

    private static readonly JapanChoiceView[] AllViews =
    [
        new(false, CountryChoiceState.Missing, true, JpOptInGate.NotSelected),
        new(true, CountryChoiceState.On, true, JpOptInGate.OptedIn),
        new(false, CountryChoiceState.Off, true, JpOptInGate.OptedIn),
        new(true, CountryChoiceState.Corrupt, true, JpOptInGate.OptedIn),
        new(false, CountryChoiceState.Missing, true, JpOptInGate.Unverifiable),
        new(false, CountryChoiceState.UnknownVersion, false, JpOptInGate.Unverifiable),
    ];

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void EveryShownJapanStateSaysThatEarlierClipboardTextIsNotRechecked(int index)
    {
        var view = AllViews[index];
        using var host = new DispatcherAffineTestHost();
        var (text, visible, boxVisible) = host.Dispatcher.Invoke(() =>
        {
            var window = new SettingsWindow();
            window.RenderState(State(view));
            var result = (Note(window).Text, Note(window).Visibility == System.Windows.Visibility.Visible, Box(window).Visibility == System.Windows.Visibility.Visible);
            window.Close();
            return result;
        });

        Assert.True(boxVisible);
        Assert.True(visible);
        Assert.Contains(SettingsWindow.JapanNotRetroactiveNote, text);
        Assert.Contains("not re-checked", text);
    }

    [Fact]
    public void TheStateSpecificNoteIsKeptAndTheSentenceIsAppended()
    {
        using var host = new DispatcherAffineTestHost();
        var text = host.Dispatcher.Invoke(() =>
        {
            var window = new SettingsWindow();
            window.RenderState(State(new JapanChoiceView(false, CountryChoiceState.Missing, true, JpOptInGate.NotSelected)));
            var result = Note(window).Text;
            window.Close();
            return result;
        });

        // 0.4.1: a missing record is not proof that Japan was never enabled, so the note says "not enabled, OR no verified record was found".
        Assert.StartsWith("Japan detection has not been enabled, or no verified enablement record was found.", text);
        Assert.EndsWith(SettingsWindow.JapanNotRetroactiveNote, text);
    }

    // 0.6.1: one sentence of the "could not be verified" note had no translation and stayed English on the Korean screen.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void EveryShownJapanSentenceHasKorean(int index)
    {
        using var host = new DispatcherAffineTestHost();
        var text = host.Dispatcher.Invoke(() =>
        {
            var window = new SettingsWindow();
            window.RenderState(State(AllViews[index]));
            var result = Note(window).Text;
            window.Close();
            return result;
        });

        Assert.DoesNotMatch("[A-Za-z]{2,} [A-Za-z]{2,}", KoreanText.ToKorean(text));
    }

    [Fact]
    public void WithoutAJapanOfferNeitherTheControlNorTheSentenceIsShown()
    {
        using var host = new DispatcherAffineTestHost();
        var (boxVisible, noteVisible) = host.Dispatcher.Invoke(() =>
        {
            var window = new SettingsWindow();
            window.RenderState(State(japan: null));
            var result = (Box(window).Visibility == System.Windows.Visibility.Visible, Note(window).Visibility == System.Windows.Visibility.Visible);
            window.Close();
            return result;
        });

        Assert.False(boxVisible);
        Assert.False(noteVisible);
    }
}
