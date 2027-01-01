using System.Windows;
using System.Windows.Controls;
using Privon.App;
using Privon.AuProductIntegration;
using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.InProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;

namespace Privon.App.Tests;

// PRIVON 0.6.1 (B2). What the Settings window draws for the United Kingdom, Brazil, India, Canada and Australia controls, for every gate, stored record and
// read failure: the words, the checked state, whether it can be changed, the order, and which request a change raises. Written before the five copies of this
// code were merged, so the merge is held to exactly what the window showed before it. Real WPF controls on an STA thread, never shown.
public sealed class CountrySettingsRenderTests
{
    public enum Gate { NotSelected, Unverifiable, OptedIn }

    private sealed record Pack(string Name, string Short, string Article, Func<bool, CountryChoiceState, bool, Gate, SettingsViewState> State);

    private static SettingsViewState Empty => new(PhoneEnabled: true, EmailEnabled: true, Exceptions: [], MasterKeyUnavailable: false, StatusMessage: null);

    private static TGate As<TGate>(Gate gate) where TGate : struct, Enum => Enum.Parse<TGate>(gate.ToString());

    private static readonly Pack[] Packs =
    [
        new("United Kingdom", "UK", "A", (enabled, basis, editable, gate) => Empty with { UkChoice = new(enabled, basis, editable, As<UkOptInGate>(gate)) }),
        new("Brazil", "Brazil", "A", (enabled, basis, editable, gate) => Empty with { BrChoice = new(enabled, basis, editable, As<BrOptInGate>(gate)) }),
        new("India", "India", "An", (enabled, basis, editable, gate) => Empty with { InChoice = new(enabled, basis, editable, As<InOptInGate>(gate)) }),
        new("Canada", "Canada", "A", (enabled, basis, editable, gate) => Empty with { CaChoice = new(enabled, basis, editable, As<CaOptInGate>(gate)) }),
        new("Australia", "Australia", "An", (enabled, basis, editable, gate) => Empty with { AuChoice = new(enabled, basis, editable, As<AuOptInGate>(gate)) }),
    ];

    private static string NotRetroactive(Pack p) => $"Text copied before {p.Name} detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private static string Note(Pack p, Gate gate, CountryChoiceState basis, bool editable)
    {
        string? state = gate switch
        {
            Gate.NotSelected => $"{p.Name} detection has not been enabled, or no verified enablement record was found. {p.Short} detectors remain inactive until you enable this feature.",
            Gate.Unverifiable when editable => $"The {p.Name} detection enablement record could not be verified, so {p.Short} detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Gate.Unverifiable => $"The {p.Name} detection enablement record could not be verified or was written by a newer version, so it cannot be changed. {p.Short} detection is off.",
            _ => basis switch
            {
                CountryChoiceState.Corrupt or CountryChoiceState.Unauthenticated => $"{p.Name} detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. {p.Short} detection is Off by default until you enable it.",
                // The article is each pack's own ("A Canada" since 0.6.1; the window said "An Canada" before).
                CountryChoiceState.UnknownVersion => $"{p.Article} {p.Name} on/off setting saved by a newer version exists and cannot be changed. Because {p.Short} detection was enabled earlier, it stays on as a protective fallback.",
                _ => null,
            },
        };
        return state is null ? NotRetroactive(p) : state + " " + NotRetroactive(p);
    }

    private static string Unreadable(Pack p) =>
        $"The current {p.Name} detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";

    private static IEnumerable<DependencyObject> Tree(DependencyObject element) =>
        LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().SelectMany(child => Tree(child).Prepend(child));

    private static CheckBox Box(SettingsWindow window, string name) =>
        Tree(window).OfType<CheckBox>().Single(box => Equals(box.Content, $"{name} personal information detection"));

    private static TextBlock NoteOf(CheckBox box)
    {
        var siblings = ((Panel)box.Parent).Children;
        return (TextBlock)siblings[siblings.IndexOf(box) + 1];
    }

    private static TextBlock Header(SettingsWindow window) => Tree(window).OfType<TextBlock>().Single(block => block.Text == "Country Scope");

    private static T OnWindow<T>(Func<SettingsWindow, T> read)
    {
        using var host = new DispatcherAffineTestHost();
        return host.Dispatcher.Invoke(() =>
        {
            var window = new SettingsWindow();
            var result = read(window);
            window.Close();
            return result;
        });
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryGateAndStoredRecordIsDrawnAsBefore(int index)
    {
        var pack = Packs[index];
        var differences = OnWindow(window =>
        {
            var found = new List<string>();
            foreach (var gate in Enum.GetValues<Gate>())
            foreach (var basis in Enum.GetValues<CountryChoiceState>())
            foreach (var editable in new[] { true, false })
            foreach (var enabled in new[] { true, false })
            {
                window.RenderState(pack.State(enabled, basis, editable, gate));
                var box = Box(window, pack.Name);
                var note = NoteOf(box);
                var expected = (Checked: (bool?)enabled, Editable: editable, Box: Visibility.Visible, Note: Visibility.Visible, Header: Visibility.Visible, Text: Note(pack, gate, basis, editable));
                var actual = (Checked: box.IsChecked, Editable: box.IsEnabled, Box: box.Visibility, Note: note.Visibility, Header: Header(window).Visibility, Text: note.Text);
                if (expected != actual) found.Add($"{gate}/{basis}/editable={editable}/enabled={enabled}: {actual}");
            }

            return found;
        });

        Assert.Empty(differences);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void AStateThatCannotBeReadIsNeitherOnNorOff(int index)
    {
        var pack = Packs[index];
        var (isChecked, editable, text, visible) = OnWindow(window =>
        {
            var state = pack.State(false, CountryChoiceState.Unauthenticated, false, Gate.Unverifiable) with { StatusMessage = SettingsCoordinator.CountrySettingsUnreadableMessage };
            window.RenderState(state);
            var box = Box(window, pack.Name);
            return (box.IsChecked, box.IsEnabled, NoteOf(box).Text, NoteOf(box).Visibility == Visibility.Visible);
        });

        Assert.Null(isChecked);
        Assert.False(editable);
        Assert.True(visible);
        Assert.Equal(Unreadable(pack), text);
    }

    [Fact]
    public void APackThatIsNotOfferedShowsNeitherControlNorNote()
    {
        var shown = OnWindow(window =>
        {
            foreach (var pack in Packs) window.RenderState(pack.State(true, CountryChoiceState.On, true, Gate.OptedIn));
            window.RenderState(Empty);
            var visible = Packs.Where(p => Box(window, p.Name).Visibility == Visibility.Visible || NoteOf(Box(window, p.Name)).Visibility == Visibility.Visible)
                .Select(p => p.Name).ToList();
            if (Header(window).Visibility == Visibility.Visible) visible.Add("header");
            return visible;
        });

        Assert.Empty(shown);
    }

    // The sentences carry the country's name, so the source-text check in KoreanTextTests cannot see them: every drawn text is looked up instead.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void EveryDrawnSentenceHasKorean(int index)
    {
        var pack = Packs[index];
        var drawn = OnWindow(window =>
        {
            var texts = new HashSet<string>();
            foreach (var gate in Enum.GetValues<Gate>())
            foreach (var basis in Enum.GetValues<CountryChoiceState>())
            foreach (var editable in new[] { true, false })
            {
                window.RenderState(pack.State(false, basis, editable, gate));
                var box = Box(window, pack.Name);
                texts.Add((string)box.Content);
                texts.Add(NoteOf(box).Text);
            }

            window.RenderState(pack.State(false, CountryChoiceState.Unauthenticated, false, Gate.Unverifiable) with { StatusMessage = SettingsCoordinator.CountrySettingsUnreadableMessage });
            texts.Add(NoteOf(Box(window, pack.Name)).Text);
            return texts;
        });

        var untranslated = drawn.Where(text => System.Text.RegularExpressions.Regex.IsMatch(KoreanText.ToKorean(text), "[A-Za-z]{2,} [A-Za-z]{2,}")).ToList();
        Assert.True(untranslated.Count == 0, string.Join("\n", untranslated));
    }

    [Fact]
    public void TheCountryControlsKeepTheirOrder()
    {
        var order = OnWindow(window => Tree(window).OfType<CheckBox>()
            .Select(box => (string)box.Content)
            .Where(text => text.EndsWith(" personal information detection", StringComparison.Ordinal))
            .ToList());

        Assert.Equal(
            new[] { "United States", "Japan", "United Kingdom", "Brazil", "India", "Canada", "Australia" }.Select(n => n + " personal information detection"),
            order);
    }

    [Fact]
    public void AChangeRaisesOnlyItsOwnPacksRequestAndDrawingRaisesNone()
    {
        var raised = OnWindow(window =>
        {
            var seen = new List<string>();
            window.UnitedStatesToggleRequested += (_, on) => seen.Add($"United States={on}");
            window.JapanToggleRequested += (_, on) => seen.Add($"Japan={on}");
            window.UkToggleRequested += (_, on) => seen.Add($"United Kingdom={on}");
            window.BrToggleRequested += (_, on) => seen.Add($"Brazil={on}");
            window.InToggleRequested += (_, on) => seen.Add($"India={on}");
            window.CaToggleRequested += (_, on) => seen.Add($"Canada={on}");
            window.AuToggleRequested += (_, on) => seen.Add($"Australia={on}");

            foreach (var pack in Packs)
            {
                window.RenderState(pack.State(true, CountryChoiceState.On, true, Gate.OptedIn));
                window.RenderState(pack.State(false, CountryChoiceState.Off, true, Gate.OptedIn));
            }

            Assert.Empty(seen);
            foreach (var pack in Packs)
            {
                var box = Box(window, pack.Name);
                box.IsChecked = true;
                box.IsChecked = false;
            }

            return seen;
        });

        Assert.Equal(Packs.SelectMany(p => new[] { $"{p.Name}=True", $"{p.Name}=False" }), raised);
    }
}
