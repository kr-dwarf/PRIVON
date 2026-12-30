using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Privon.App;
using Privon.Detection;

namespace Privon.App.Tests;

// PRIVON 0.6.1 (B5). The settings window has four groups; the Lifetime group opens the lifetime window; coming back to the window reads the connection status
// again without clearing what is being typed; the replacement-language names follow the screen language. Real WPF controls on an STA thread, never shown.
public sealed class SettingsGroupsTests
{
    private static SettingsViewState State(NativeMessagingRegistrationReadiness chrome = NativeMessagingRegistrationReadiness.Fresh, ReplacementLanguage? language = null) => new(
        PhoneEnabled: true, EmailEnabled: true, Exceptions: [], MasterKeyUnavailable: false, StatusMessage: null,
        ChromeNativeMessagingReadiness: chrome, ReplacementLanguage: language);

    private static T Field<T>(SettingsWindow window, string name) =>
        (T)typeof(SettingsWindow).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;

    private static IEnumerable<DependencyObject> Tree(DependencyObject element) =>
        LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>().SelectMany(child => Tree(child).Prepend(child));

    private static List<TabItem> Groups(SettingsWindow window) => Tree(window).OfType<TabControl>().Single().Items.Cast<TabItem>().ToList();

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

    [Fact]
    public void TheFourGroupsHoldTheirControls()
    {
        var (headers, places) = OnWindow(window =>
        {
            var groups = Groups(window);
            string GroupOf(string field) => (string)groups.Single(g => Tree(g).Contains(Field<DependencyObject>(window, field))).Header;
            return (groups.Select(g => (string)g.Header).ToList(), new[]
            {
                GroupOf("_phoneToggle"), GroupOf("_unitedStatesToggle"), GroupOf("_japanToggle"), GroupOf("_exceptionList"),
                GroupOf("_chromeStatusText"), GroupOf("_edgeStatusText"), GroupOf("_languageBox"), GroupOf("_screenLanguageBox"),
            });
        });

        Assert.Equal(["Protection", "Lifetime", "Connections", "Language & other"], headers);
        Assert.Equal(["Protection", "Protection", "Protection", "Protection", "Connections", "Connections", "Language & other", "Language & other"], places);
        Assert.All(headers, header => Assert.NotEqual(header, KoreanText.ToKorean(header)));
    }

    [Fact]
    public void TheTwoBannersStayOutsideTheGroups()
    {
        var inside = OnWindow(window =>
        {
            var grouped = Groups(window).SelectMany(Tree).ToHashSet();
            return (grouped.Contains(Field<DependencyObject>(window, "_degradedBannerText")), grouped.Contains(Field<DependencyObject>(window, "_statusText")));
        });

        Assert.Equal((false, false), inside);
    }

    [Fact]
    public void TheLifetimeButtonAsksForTheLifetimeWindow()
    {
        var (asked, korean) = OnWindow(window =>
        {
            int count = 0;
            window.LifetimeSettingsRequested += (_, _) => count++;
            var button = Tree(Groups(window)[1]).OfType<Button>().Single();
            button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            var note = Tree(Groups(window)[1]).OfType<TextBlock>().Single();
            return (count, new[] { (string)button.Content, note.Text }.Select(KoreanText.ToKorean).ToList());
        });

        Assert.Equal(1, asked);
        Assert.All(korean, text => Assert.DoesNotMatch("[A-Za-z]{2,} [A-Za-z]{2,}", text));
    }

    [Fact]
    public void ComingBackToTheWindowAsksForTheConnectionStatusOnce_AndTheFirstActivationDoesNot()
    {
        var counts = OnWindow(window =>
        {
            int count = 0;
            window.ConnectionStatusRefreshRequested += (_, _) => count++;
            void Raise(string method) =>
                typeof(Window).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(window, [EventArgs.Empty]);

            var seen = new List<int>();
            Raise("OnActivated");
            seen.Add(count);
            Raise("OnDeactivated");
            Raise("OnActivated");
            seen.Add(count);
            Raise("OnActivated");
            seen.Add(count);
            return seen;
        });

        Assert.Equal([0, 1, 1], counts);
    }

    [Fact]
    public void RedrawingTheConnectionStatusKeepsWhatIsBeingTyped()
    {
        var (status, typed) = OnWindow(window =>
        {
            window.RenderState(State());
            Field<TextBox>(window, "_valueBox").Text = "010-1234";
            window.RenderConnectionStatus(NativeMessagingRegistrationReadiness.Ready, NativeMessagingRegistrationReadiness.Failed);
            return (Field<TextBlock>(window, "_chromeStatusText").Text, Field<TextBox>(window, "_valueBox").Text);
        });

        Assert.Equal("Chrome: connected", status);
        Assert.Equal("010-1234", typed);
    }

    [Fact]
    public void TheReplacementLanguageNamesFollowTheScreenLanguage()
    {
        var before = Ui.Language;
        try
        {
            var (english, korean) = OnWindow(window =>
            {
                List<string> Names() => Field<ComboBox>(window, "_languageBox").Items.Cast<ComboBoxItem>().Select(i => (string)i.Content).ToList();
                Ui.Language = UiLanguage.English;
                window.RenderState(State(language: ReplacementLanguage.ContractDefault));
                var first = Names();
                Ui.Language = UiLanguage.Korean;
                window.RenderState(State(language: ReplacementLanguage.ContractDefault));
                return (first, Names());
            });

            Assert.Equal(["Korean (default)", "English", "Japanese"], english);
            Assert.Equal(["한국어(기본)", "English", "日本語"], korean);
        }
        finally
        {
            Ui.Language = before;
        }
    }

    [Fact]
    public void TheCountryEntrySaysWhenOneOfTheFoldedLinesNeedsLookingAt()
    {
        Exception? failure = null;
        var texts = new List<string>();
        var before = Ui.Language;
        var thread = new Thread(() =>
        {
            try
            {
                Ui.Language = UiLanguage.English;
                using var tray = new WinFormsTrayIconSurface();
                var countries = (System.Windows.Forms.ToolStripMenuItem)typeof(WinFormsTrayIconSurface)
                    .GetField("_countriesItem", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;

                tray.SetUkReadiness(new UkReadinessPresentation(UkReadinessKind.EnabledConfigured, "UK", "UK"));
                texts.Add(countries.Text!);
                tray.SetAuReadiness(new AuReadinessPresentation(AuReadinessKind.ActivationUnverified, "AU", "AU"));
                texts.Add(countries.Text!);
                tray.SetUkReadiness(new UkReadinessPresentation(UkReadinessKind.EnabledConfigured, "UK", "UK"));
                texts.Add(countries.Text!);   // another line being fine does not take the mark away
                tray.SetAuReadiness(new AuReadinessPresentation(AuReadinessKind.NotEnabled, "AU", "AU"));
                texts.Add(countries.Text!);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        bool finished = thread.Join(TimeSpan.FromSeconds(30));
        Ui.Language = before;

        Assert.True(finished);
        Assert.Null(failure);
        Assert.Equal(["Country detection", "Country detection (check)", "Country detection (check)", "Country detection"], texts);
    }

    [Fact]
    public void TheTrayMenuStartsWithWhatRemains_AndKeepsTheCountryLinesUnderOneEntry()
    {
        Exception? failure = null;
        (bool hiddenBefore, List<string> order, int underCountries, bool shownAfter) outcome = default;
        var thread = new Thread(() =>
        {
            try
            {
                using var tray = new WinFormsTrayIconSurface();
                object Get(string name) => typeof(WinFormsTrayIconSurface).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(tray)!;
                var menu = (System.Windows.Forms.ContextMenuStrip)Get("_menu");
                var countries = (System.Windows.Forms.ToolStripMenuItem)Get("_countriesItem");
                bool hidden = !countries.Available;
                tray.SetUkReadiness(UkReadinessPresenter.Unknown());
                outcome = (hidden,
                    menu.Items.Cast<System.Windows.Forms.ToolStripItem>().Take(4)
                        .Select(item => item == Get("_lifetimeItem") ? "lifetime" : item == countries ? "countries" : item.GetType().Name).ToList(),
                    countries.DropDownItems.Count, countries.Available);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));

        Assert.Null(failure);
        Assert.True(outcome.hiddenBefore);
        Assert.Equal(["lifetime", "ToolStripSeparator", "countries", "ToolStripSeparator"], outcome.order);
        Assert.Equal(7, outcome.underCountries);
        Assert.True(outcome.shownAfter);
    }
}
