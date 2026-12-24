using System.Windows;
using System.Windows.Controls;
using Privon.Detection;

namespace Privon.App;

/// <summary>
/// PRIVON v0.2.1 Gate 3C -- the only production implementation of <see cref="ISettingsSurface"/>.
/// Built entirely in code (no separate .xaml), matching <see cref="DecisionPromptWindow"/>'s own
/// established style. UNLIKE <see cref="DecisionPromptWindow"/>, this window is a NORMAL, activating
/// window -- no <c>ShowActivated = false</c>, no <c>WS_EX_NOACTIVATE</c> -- it needs real keyboard
/// focus for exception-value entry (SETTINGS_ACTIVATES_NORMALLY, this Gate's own instruction).
///
/// INTENTIONALLY MINIMAL (this Gate's own UI DESIGN instruction): Protection Scope (Phone/Email
/// toggles only), User Exceptions (type selector limited to Phone/Email, one value field, Add,
/// list, Delete selected, Reset exceptions), Reset protection scope, and two independent optional
/// status/banner lines (see DEGRADED_STORAGE_STATUS_CORRECTION below) -- no dashboard, no
/// analytics, no extra settings, no fake detector categories (Name/Address/Company/IP/MAC/GPS never
/// appear as a selectable/interactive control anywhere in this type), no restoration/undo.
///
/// SOURCE_OF_TRUTH / RENDER_ONLY: this window holds only transient display state -- every value it
/// shows comes from the most recent <see cref="RenderState"/> call, driven entirely by
/// <see cref="SettingsCoordinator"/>. SUPPRESS_PROGRAMMATIC_REENTRY: setting a toggle's
/// <c>IsChecked</c> from <see cref="RenderState"/> would otherwise re-fire that toggle's own Checked/Unchecked
/// handler (a standard WPF <c>ToggleButton</c> behavior) and re-raise
/// <see cref="PhoneToggleRequested"/>/<see cref="EmailToggleRequested"/> for a state the user never
/// actually requested -- <see cref="_suppressToggleEvents"/> guards against that.
///
/// TOGGLE_INPUT_PATHS: the three checkboxes (Phone, Email, United States) raise their request from the
/// control's Checked/Unchecked change -- the one thing the mouse, the space key AND the UI Automation Toggle
/// pattern (what a screen reader uses, which never raises Click) all do to the control. A change made by
/// anything other than <see cref="RenderState"/> is therefore a request; that it came through an input path of
/// the control is a property of this surface, not proof of a person's intent.
///
/// DEGRADED_STORAGE_STATUS_CORRECTION (PRIVON v0.2.1 Gate 3C audit correction): the degraded-
/// storage explanation (<see cref="SettingsViewState.MasterKeyUnavailable"/>) and a transient
/// action/mutation-failure message (<see cref="SettingsViewState.StatusMessage"/>) are two
/// INDEPENDENT facts that may both be true at once -- <see cref="_degradedBannerText"/> and
/// <see cref="_statusText"/> are two separate <see cref="TextBlock"/> regions, each shown/hidden
/// from its own field only, in <see cref="RenderState"/>. A prior version of this type (and
/// <see cref="SettingsCoordinator"/>) let a non-null <c>StatusMessage</c> silently replace the
/// degraded-storage banner -- see <see cref="SettingsCoordinator"/>'s own class doc for the root
/// cause. Neither region is ever inferred from the other; <see cref="_degradedBannerText"/>'s own
/// fixed text is <see cref="SettingsCoordinator.MasterKeyUnavailableBanner"/> (the SAME approved
/// generic wording <see cref="SettingsCoordinator"/> already owns -- reused here, never duplicated
/// or paraphrased, and never derived from master-key/DPAPI/filesystem internals, which this window
/// never inspects).
///
/// PRIVACY_UI: the raw exception-value text field is cleared after every Add attempt (success or
/// rejection) -- never left echoing a value that may have just been rejected as a duplicate
/// candidate/type-mismatch -- and no PII value is ever placed into this window's <see cref="Window.Title"/>.
///
/// PRIVON 0.3.2 Gate 032-B1 -- BRANDING_ONLY: <see cref="Window.Icon"/> and a restrained header
/// wordmark image are now sourced from <see cref="BrandResources"/> (this assembly's own embedded
/// PNG/ICO resources, never a filesystem path). Purely visual -- no control behavior, no
/// provisioning/security state logic, and no architectural change to this window.
/// </summary>
internal sealed class SettingsWindow : Window, ISettingsSurface, ILanguageSettingsSurface
{
    // CheckBox/RadioButton/TextBox/Button/ListBox are ambiguous between System.Windows.Controls and
    // System.Windows.Forms in this project (UseWPF + UseWindowsForms both true -- see
    // Privon.App.csproj) -- fully qualified here, matching DecisionPromptWindow's own established
    // precedent for System.Windows.Controls.Button.
    private readonly System.Windows.Controls.CheckBox _phoneToggle;
    private readonly System.Windows.Controls.CheckBox _emailToggle;
    private readonly System.Windows.Controls.RadioButton _typePhone;
    private readonly System.Windows.Controls.RadioButton _typeEmail;
    private readonly System.Windows.Controls.TextBox _valueBox;
    private readonly System.Windows.Controls.Button _addButton;
    private readonly System.Windows.Controls.ListBox _exceptionList;
    private readonly System.Windows.Controls.Button _deleteSelectedButton;
    private readonly System.Windows.Controls.Button _resetExceptionsButton;
    private readonly System.Windows.Controls.Button _resetProtectionScopeButton;

    // PRIVON 0.4.9 -- the replacement display language. Display only: it never changes what is detected. Collapsed when the state carries no language.
    private readonly TextBlock _languageHeader;
    private readonly System.Windows.Controls.ComboBox _languageBox;
    private readonly TextBlock _languageNote;

    private static readonly (Privon.Detection.ReplacementLanguage Language, string Name)[] LanguageChoices =
    [
        (Privon.Detection.ReplacementLanguage.ContractDefault, "Korean (default)"),
        (Privon.Detection.ReplacementLanguage.English, "English"),
        (Privon.Detection.ReplacementLanguage.Japanese, "Japanese"),
    ];

    // PRIVON 0.4.0 T-1 -- the United States ON/OFF control. The whole section is collapsed unless the rendered state carries a
    // UnitedStatesChoice (only an explicit internal opt-in does), so a shipped window shows exactly what it always did. Its event is raised from
    // the control's Checked/Unchecked change (mouse, space key and the UI Automation Toggle pattern all change it) and never while RenderState
    // is writing the control (_suppressToggleEvents).
    private readonly TextBlock _countryHeader;
    private readonly System.Windows.Controls.CheckBox _unitedStatesToggle;
    private readonly TextBlock _unitedStatesNote;

    // PRIVON 0.4.1 -- the Japan ON/OFF control: same rules as the United States one above, independent of it.
    // Said in every state in which the Japan control is shown: turning detection on does not re-check anything copied earlier (no automatic re-evaluation of an
    // earlier clipboard generation exists); it applies to text copied afterward.
    internal const string JapanNotRetroactiveNote = "Text copied before Japan detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private readonly System.Windows.Controls.CheckBox _japanToggle;
    private readonly TextBlock _japanNote;

    // PRIVON 0.4.2 -- the United Kingdom ON/OFF control: same rules as the United States and Japan ones, independent of them.
    internal const string UkNotRetroactiveNote = "Text copied before United Kingdom detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private readonly System.Windows.Controls.CheckBox _ukToggle;
    private readonly TextBlock _ukNote;

    // PRIVON 0.4.3 -- the Brazil ON/OFF control: same rules as the United States and Japan ones, independent of them.
    internal const string BrNotRetroactiveNote = "Text copied before Brazil detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private readonly System.Windows.Controls.CheckBox _brToggle;
    private readonly TextBlock _brNote;

    // PRIVON 0.4.4 -- the India ON/OFF control: same rules as the United States and Japan ones, independent of them.
    internal const string InNotRetroactiveNote = "Text copied before India detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private readonly System.Windows.Controls.CheckBox _inToggle;
    private readonly TextBlock _inNote;

    // PRIVON 0.4.5 -- the Canada ON/OFF control: same rules as the other country controls, independent of them.
    internal const string CaNotRetroactiveNote = "Text copied before Canada detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private readonly System.Windows.Controls.CheckBox _caToggle;
    private readonly TextBlock _caNote;

    // PRIVON 0.4.6 -- the Australia ON/OFF control: same rules as the other country controls, independent of them.
    internal const string AuNotRetroactiveNote = "Text copied before Australia detection was turned on is not re-checked. Detection applies to text you copy afterward.";

    private readonly System.Windows.Controls.CheckBox _auToggle;
    private readonly TextBlock _auNote;

    // PRIVON 0.3.1 Gate E5G.1C -- the minimum functional Chrome Native Messaging setup surface.
    // _chromeStatusText always reflects the most recent SettingsViewState.ChromeNativeMessagingReadiness
    // (RENDER_ONLY, same discipline as every other control here); the two action buttons are
    // mutually-exclusive-visible per readiness (see RenderChromeSection) -- never both shown at once,
    // and never shown at all for Ready/ForeignBlocked/OrphanBlocked/Failed (no adopt/delete action
    // exists for a blocked or already-ready state).
    private readonly TextBlock _chromeStatusText;
    private readonly System.Windows.Controls.Button _chromeSetupButton;
    private readonly System.Windows.Controls.Button _chromeRepairButton;

    // PRIVON 0.3.1 Gate E5G.1G -- retained Edge presentation fields. The Chrome-only remediation
    // renders them as explicitly unavailable and exposes neither action while the shared release
    // policy defers Edge; the readiness-based rendering remains dormant for future reactivation.
    private readonly TextBlock _edgeStatusText;
    private readonly System.Windows.Controls.Button _edgeSetupButton;
    private readonly System.Windows.Controls.Button _edgeRepairButton;

    // DEGRADED_STORAGE_STATUS_CORRECTION (PRIVON v0.2.1 Gate 3C audit correction): two
    // INDEPENDENT regions, never one shared field -- MasterKeyUnavailable (degraded-storage
    // explanation) and StatusMessage (transient action/mutation feedback) are two distinct facts
    // that may both be true at once (SettingsViewState's own SOURCE_OF_TRUTH doc), so each gets its
    // own TextBlock, each shown/hidden from its own state field only. Neither rendering branch below
    // ever reads the other field -- that is precisely what let a mutation-failure StatusMessage
    // silently erase the degraded banner before this correction.
    private readonly TextBlock _degradedBannerText;
    private readonly TextBlock _statusText;

    private bool _suppressToggleEvents;

    private readonly TextBlock _screenLanguageHeader;
    private readonly System.Windows.Controls.ComboBox _screenLanguageBox;
    // What each element said in English and what was drawn for it, so a language change can redraw text no render touched.
    private readonly Dictionary<DependencyObject, (string English, string Shown)> _drawn = [];

    public event EventHandler<UiLanguage>? UiLanguageChangeRequested;

    public SettingsWindow()
    {
        Title = "PRIVON Settings";
        Width = 420;
        Height = 480;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Icon = BrandResources.LoadWindowIconImage();

        // PRIVON 0.3.2 Gate 032-B1 -- restrained header brand treatment only: the official
        // horizontal PV + PRIVON wordmark, loaded from this assembly's own embedded resource
        // (never an absolute filesystem path), Stretch=Uniform with only Height constrained so its
        // native 385x120 aspect ratio is always preserved regardless of window width.
        var wordmark = new System.Windows.Controls.Image
        {
            Source = BrandResources.LoadWordmarkImage(),
            Height = 40,
            Stretch = System.Windows.Media.Stretch.Uniform,
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
            Margin = new Thickness(16, 12, 16, 4),
        };

        _degradedBannerText = new TextBlock
        {
            Text = SettingsCoordinator.MasterKeyUnavailableBanner,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 12, 16, 4),
            Foreground = System.Windows.Media.Brushes.DarkOrange,
            FontWeight = FontWeights.Bold,
            Visibility = Visibility.Collapsed,
        };

        _statusText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 4, 16, 4),
            Foreground = System.Windows.Media.Brushes.DarkRed,
            Visibility = Visibility.Collapsed,
        };

        var scopeHeader = new TextBlock { Text = "Protection Scope", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4) };
        _phoneToggle = new System.Windows.Controls.CheckBox { Content = "Phone", Margin = new Thickness(16, 2, 16, 2) };
        _emailToggle = new System.Windows.Controls.CheckBox { Content = "Email", Margin = new Thickness(16, 2, 16, 2) };
        RoutedEventHandler phoneChanged = (_, _) => { if (!_suppressToggleEvents) PhoneToggleRequested?.Invoke(this, _phoneToggle.IsChecked == true); };
        RoutedEventHandler emailChanged = (_, _) => { if (!_suppressToggleEvents) EmailToggleRequested?.Invoke(this, _emailToggle.IsChecked == true); };
        _phoneToggle.Checked += phoneChanged;
        _phoneToggle.Unchecked += phoneChanged;
        _emailToggle.Checked += emailChanged;
        _emailToggle.Unchecked += emailChanged;

        _countryHeader = new TextBlock { Text = "Country Scope", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4), Visibility = Visibility.Collapsed };
        _unitedStatesToggle = new System.Windows.Controls.CheckBox
        {
            Content = "United States personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler unitedStatesChanged = (_, _) => { if (!_suppressToggleEvents) UnitedStatesToggleRequested?.Invoke(this, _unitedStatesToggle.IsChecked == true); };
        _unitedStatesToggle.Checked += unitedStatesChanged;
        _unitedStatesToggle.Unchecked += unitedStatesChanged;
        _unitedStatesNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        _japanToggle = new System.Windows.Controls.CheckBox
        {
            Content = "Japan personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler japanChanged = (_, _) => { if (!_suppressToggleEvents) JapanToggleRequested?.Invoke(this, _japanToggle.IsChecked == true); };
        _japanToggle.Checked += japanChanged;
        _japanToggle.Unchecked += japanChanged;
        _japanNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        _ukToggle = new System.Windows.Controls.CheckBox
        {
            Content = "United Kingdom personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler ukChanged = (_, _) => { if (!_suppressToggleEvents) UkToggleRequested?.Invoke(this, _ukToggle.IsChecked == true); };
        _ukToggle.Checked += ukChanged;
        _ukToggle.Unchecked += ukChanged;
        _ukNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        _brToggle = new System.Windows.Controls.CheckBox
        {
            Content = "Brazil personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler brChanged = (_, _) => { if (!_suppressToggleEvents) BrToggleRequested?.Invoke(this, _brToggle.IsChecked == true); };
        _brToggle.Checked += brChanged;
        _brToggle.Unchecked += brChanged;
        _brNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        _inToggle = new System.Windows.Controls.CheckBox
        {
            Content = "India personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler inChanged = (_, _) => { if (!_suppressToggleEvents) InToggleRequested?.Invoke(this, _inToggle.IsChecked == true); };
        _inToggle.Checked += inChanged;
        _inToggle.Unchecked += inChanged;
        _inNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        _caToggle = new System.Windows.Controls.CheckBox
        {
            Content = "Canada personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler caChanged = (_, _) => { if (!_suppressToggleEvents) CaToggleRequested?.Invoke(this, _caToggle.IsChecked == true); };
        _caToggle.Checked += caChanged;
        _caToggle.Unchecked += caChanged;
        _caNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        _auToggle = new System.Windows.Controls.CheckBox
        {
            Content = "Australia personal information detection",
            Margin = new Thickness(16, 2, 16, 2),
            Visibility = Visibility.Collapsed,
        };
        RoutedEventHandler auChanged = (_, _) => { if (!_suppressToggleEvents) AuToggleRequested?.Invoke(this, _auToggle.IsChecked == true); };
        _auToggle.Checked += auChanged;
        _auToggle.Unchecked += auChanged;
        _auNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };

        // 0.5.0 screen language. Its own names are never translated, so either language can always be found again.
        _screenLanguageHeader = new TextBlock { Text = "Screen language / 화면 언어", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4), Visibility = Visibility.Collapsed };
        _screenLanguageBox = new System.Windows.Controls.ComboBox { Margin = new Thickness(16, 0, 16, 8), Visibility = Visibility.Collapsed };
        _screenLanguageBox.Items.Add("English");
        _screenLanguageBox.Items.Add("한국어");
        _screenLanguageBox.SelectionChanged += (_, _) =>
        {
            if (_suppressToggleEvents || _screenLanguageBox.SelectedIndex < 0) return;
            UiLanguageChangeRequested?.Invoke(this, _screenLanguageBox.SelectedIndex == 1 ? UiLanguage.Korean : UiLanguage.English);
        };

        _resetProtectionScopeButton = new System.Windows.Controls.Button { Content = "Reset protection scope", Margin = new Thickness(16, 4, 16, 8), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        _resetProtectionScopeButton.Click += (_, _) => ConfirmThenRaise("Reset the protection scope to its defaults?", () => ResetProtectionScopeRequested?.Invoke(this, EventArgs.Empty));

        var exceptionsHeader = new TextBlock { Text = "User Exceptions", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4) };

        _typePhone = new System.Windows.Controls.RadioButton { Content = "Phone", GroupName = "ExceptionType", IsChecked = true, Margin = new Thickness(0, 0, 12, 0) };
        _typeEmail = new System.Windows.Controls.RadioButton { Content = "Email", GroupName = "ExceptionType" };
        var typePanel = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(16, 0, 16, 4) };
        typePanel.Children.Add(_typePhone);
        typePanel.Children.Add(_typeEmail);

        _valueBox = new System.Windows.Controls.TextBox { Margin = new Thickness(16, 0, 16, 4) };
        _addButton = new System.Windows.Controls.Button { Content = "Add", Margin = new Thickness(16, 0, 16, 8), HorizontalAlignment = System.Windows.HorizontalAlignment.Left };
        _addButton.Click += (_, _) => RaiseAddException();

        _exceptionList = new System.Windows.Controls.ListBox { Margin = new Thickness(16, 0, 16, 4), Height = 140 };

        var listButtons = new StackPanel { Orientation = System.Windows.Controls.Orientation.Horizontal, Margin = new Thickness(16, 0, 16, 12) };
        _deleteSelectedButton = new System.Windows.Controls.Button { Content = "Delete selected", Margin = new Thickness(0, 0, 8, 0) };
        _deleteSelectedButton.Click += (_, _) => RaiseDeleteSelected();
        _resetExceptionsButton = new System.Windows.Controls.Button { Content = "Reset exceptions" };
        _resetExceptionsButton.Click += (_, _) => ConfirmThenRaise("Reset all registered exceptions?", () => ResetExceptionsRequested?.Invoke(this, EventArgs.Empty));
        listButtons.Children.Add(_deleteSelectedButton);
        listButtons.Children.Add(_resetExceptionsButton);

        // PRIVON 0.3.2 Gate 032-C2 -- "Chrome Protection" / "Connect Chrome" / "Reconnect Chrome":
        // ordinary-user wording only, never Native Messaging/registry/manifest/host/Setup/Repair
        // terminology. Edge's own header/button text below remains completely unchanged (Edge stays
        // release-gated off in 0.3.x; this gate is Chrome-only).
        var chromeHeader = new TextBlock { Text = "Chrome Protection", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4) };
        _chromeStatusText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4) };
        _chromeSetupButton = new System.Windows.Controls.Button { Content = "Connect Chrome", Margin = new Thickness(16, 0, 16, 4), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _chromeSetupButton.Click += (_, _) => ChromeNativeMessagingProvisionRequested?.Invoke(this, EventArgs.Empty);
        _chromeRepairButton = new System.Windows.Controls.Button { Content = "Reconnect Chrome", Margin = new Thickness(16, 0, 16, 8), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _chromeRepairButton.Click += (_, _) => ChromeNativeMessagingRepairRequested?.Invoke(this, EventArgs.Empty);

        var edgeHeader = new TextBlock { Text = "Edge Web/AI Protection Setup", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4) };
        _edgeStatusText = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 4) };
        _edgeSetupButton = new System.Windows.Controls.Button { Content = "Set up", Margin = new Thickness(16, 0, 16, 4), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _edgeSetupButton.Click += (_, _) => EdgeNativeMessagingProvisionRequested?.Invoke(this, EventArgs.Empty);
        _edgeRepairButton = new System.Windows.Controls.Button { Content = "Repair", Margin = new Thickness(16, 0, 16, 8), HorizontalAlignment = System.Windows.HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
        _edgeRepairButton.Click += (_, _) => EdgeNativeMessagingRepairRequested?.Invoke(this, EventArgs.Empty);

        _languageHeader = new TextBlock { Text = "Replacement Language", FontWeight = FontWeights.Bold, Margin = new Thickness(16, 8, 16, 4), Visibility = Visibility.Collapsed };
        _languageBox = new System.Windows.Controls.ComboBox { Margin = new Thickness(16, 0, 16, 4), Visibility = Visibility.Collapsed };
        foreach (var choice in LanguageChoices) _languageBox.Items.Add(choice.Name);
        // A closed, focused ComboBox changes its selection on the mouse wheel: scrolling the page must not change and save the language.
        _languageBox.PreviewMouseWheel += (_, e) =>
        {
            if (_languageBox.IsDropDownOpen) return;
            e.Handled = true;
            if (_languageBox.Parent is UIElement parent)
                parent.RaiseEvent(new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        _languageBox.SelectionChanged += (_, _) =>
        {
            if (_suppressToggleEvents || _languageBox.SelectedIndex < 0) return;
            ReplacementLanguageChangeRequested?.Invoke(this, LanguageChoices[_languageBox.SelectedIndex].Language);
        };
        _languageNote = new TextBlock { Text = "Changes only the labels written in place of protected values. It does not change what is detected.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 16, 8), Visibility = Visibility.Collapsed };

        var panel = new StackPanel();
        panel.Children.Add(wordmark);
        panel.Children.Add(_degradedBannerText);
        panel.Children.Add(_statusText);
        panel.Children.Add(scopeHeader);
        panel.Children.Add(_phoneToggle);
        panel.Children.Add(_emailToggle);
        panel.Children.Add(_resetProtectionScopeButton);
        panel.Children.Add(_languageHeader);
        panel.Children.Add(_languageBox);
        panel.Children.Add(_languageNote);
        panel.Children.Add(_screenLanguageHeader);
        panel.Children.Add(_screenLanguageBox);
        panel.Children.Add(_countryHeader);
        panel.Children.Add(_unitedStatesToggle);
        panel.Children.Add(_unitedStatesNote);
        panel.Children.Add(_japanToggle);
        panel.Children.Add(_japanNote);
        panel.Children.Add(_ukToggle);
        panel.Children.Add(_ukNote);
        panel.Children.Add(_brToggle);
        panel.Children.Add(_brNote);
        panel.Children.Add(_inToggle);
        panel.Children.Add(_inNote);
        panel.Children.Add(_caToggle);
        panel.Children.Add(_caNote);
        panel.Children.Add(_auToggle);
        panel.Children.Add(_auNote);
        panel.Children.Add(exceptionsHeader);
        panel.Children.Add(typePanel);
        panel.Children.Add(_valueBox);
        panel.Children.Add(_addButton);
        panel.Children.Add(_exceptionList);
        panel.Children.Add(listButtons);
        panel.Children.Add(chromeHeader);
        panel.Children.Add(_chromeStatusText);
        panel.Children.Add(_chromeSetupButton);
        panel.Children.Add(_chromeRepairButton);
        panel.Children.Add(edgeHeader);
        panel.Children.Add(_edgeStatusText);
        panel.Children.Add(_edgeSetupButton);
        panel.Children.Add(_edgeRepairButton);
        Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    event EventHandler? ISettingsSurface.Closed
    {
        add => Closed += value;
        remove => Closed -= value;
    }

    public event EventHandler<bool>? PhoneToggleRequested;
    public event EventHandler<bool>? EmailToggleRequested;
    public event EventHandler<bool>? UnitedStatesToggleRequested;
    public event EventHandler<bool>? JapanToggleRequested;
    public event EventHandler<bool>? UkToggleRequested;
    public event EventHandler<bool>? BrToggleRequested;

    public event EventHandler<bool>? InToggleRequested;

    public event EventHandler<bool>? CaToggleRequested;

    public event EventHandler<bool>? AuToggleRequested;

    public event EventHandler<Privon.Detection.ReplacementLanguage>? ReplacementLanguageChangeRequested;
    public event EventHandler? ResetProtectionScopeRequested;
    public event EventHandler<AddExceptionRequest>? AddExceptionRequested;
    public event EventHandler<UserExceptionValue>? DeleteExceptionRequested;
    public event EventHandler? ResetExceptionsRequested;
    public event EventHandler? ChromeNativeMessagingProvisionRequested;
    public event EventHandler? ChromeNativeMessagingRepairRequested;
    public event EventHandler? EdgeNativeMessagingProvisionRequested;
    public event EventHandler? EdgeNativeMessagingRepairRequested;

    void ISettingsSurface.Show() => Show();

    // SETTINGS_ACTIVATES_NORMALLY: a genuine foreground activation -- restores from a minimized
    // state first (a real user re-opening Settings from the tray expects it to actually come to
    // the front, not merely flash in the taskbar).
    void ISettingsSurface.Activate()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
        Activate();
    }

    void ISettingsSurface.Close() => Close();

    public void RenderState(SettingsViewState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        _suppressToggleEvents = true;
        try
        {
            _phoneToggle.IsChecked = state.PhoneEnabled;
            _emailToggle.IsChecked = state.EmailEnabled;
            var languageVisibility = state.ReplacementLanguage is null ? Visibility.Collapsed : Visibility.Visible;
            _languageHeader.Visibility = _languageBox.Visibility = _languageNote.Visibility = languageVisibility;
            _languageBox.SelectedIndex = state.ReplacementLanguage is { } language ? Array.FindIndex(LanguageChoices, choice => choice.Language == language) : -1;
            _screenLanguageHeader.Visibility = _screenLanguageBox.Visibility = state.UiLanguage is null ? Visibility.Collapsed : Visibility.Visible;
            _screenLanguageBox.SelectedIndex = state.UiLanguage is { } screen ? (screen == UiLanguage.Korean ? 1 : 0) : -1;
            // G5-R2-01 / CD-1: when the read-back for the redraw failed (after a failed save, or after a stored one) the coordinator sends one of these exact messages
            // with read-only unverifiable country views. The message says which; the controls say only that the state cannot be confirmed.
            bool countryUnreadable = state.StatusMessage == SettingsCoordinator.CountrySettingsUnreadableMessage
                || state.StatusMessage == SettingsCoordinator.CountrySavedUnreadableMessage;
            RenderUnitedStates(state.UnitedStatesChoice, countryUnreadable);
            RenderJapan(state.JapanChoice, countryUnreadable);
            RenderUk(state.UkChoice, countryUnreadable);
            RenderBr(state.BrChoice, countryUnreadable);
            RenderIn(state.InChoice, countryUnreadable);
            RenderCa(state.CaChoice, countryUnreadable);
            RenderAu(state.AuChoice, countryUnreadable);
            _countryHeader.Visibility = state.UnitedStatesChoice is not null || state.JapanChoice is not null || state.UkChoice is not null || state.BrChoice is not null || state.InChoice is not null || state.CaChoice is not null || state.AuChoice is not null ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _suppressToggleEvents = false;
        }

        _exceptionList.Items.Clear();
        foreach (var entry in state.Exceptions)
        {
            _exceptionList.Items.Add(new ExceptionListItem(entry));
        }

        // DEGRADED_STORAGE_STATUS_CORRECTION: each region reads ONLY its own state field -- never
        // "else" against the other's presence, and never any precedence between them. Both can be
        // visible at once; either, neither, or both independently.
        _degradedBannerText.Visibility = state.MasterKeyUnavailable ? Visibility.Visible : Visibility.Collapsed;

        if (string.IsNullOrEmpty(state.StatusMessage))
        {
            _statusText.Visibility = Visibility.Collapsed;
            _statusText.Text = string.Empty;
        }
        else
        {
            _statusText.Text = state.StatusMessage;
            _statusText.Visibility = Visibility.Visible;
        }

        // PRIVACY_UI: the raw entry field is always cleared on a fresh render -- never left echoing
        // a value from a prior (possibly rejected) attempt.
        _valueBox.Clear();

        RenderChromeSection(state.ChromeNativeMessagingReadiness);
        RenderEdgeSection(state.EdgeNativeMessagingReadiness);
        DrawInLanguage(this);
    }

    private void DrawInLanguage(DependencyObject element)
    {
        switch (element)
        {
            case Window window:
                window.Title = Draw(element, window.Title);
                break;
            case TextBlock block:
                block.Text = Draw(element, block.Text);
                break;
            case System.Windows.Controls.ContentControl { Content: string content } control:
                control.Content = Draw(element, content);
                break;
        }

        if (element is System.Windows.Controls.ComboBox or System.Windows.Controls.ListBox) return;   // their items are data or language names
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>()) DrawInLanguage(child);
    }

    private string Draw(DependencyObject element, string current)
    {
        // Text this window did not draw itself is new English from a render; otherwise the English it was drawn from is still the source.
        var english = _drawn.TryGetValue(element, out var known) && known.Shown == current ? known.English : current;
        var shown = KoreanText.Show(english);
        _drawn[element] = (english, shown);
        return shown;
    }

    // PRIVON 0.4.0 T-1 -- always shows the STORED truth the coordinator just reloaded: after a failed save the control is put back to the last
    // verified state, never left showing a choice that was not persisted. The note says when the checked state is only the safe default.
    private void RenderUnitedStates(UnitedStatesChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _countryHeader.Visibility = Visibility.Collapsed;
            _unitedStatesToggle.Visibility = Visibility.Collapsed;
            _unitedStatesNote.Visibility = Visibility.Collapsed;
            return;
        }

        _countryHeader.Visibility = Visibility.Visible;
        _unitedStatesToggle.Visibility = Visibility.Visible;
        _unitedStatesToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _unitedStatesToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _unitedStatesNote.Text = "The current U.S. detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _unitedStatesNote.Visibility = Visibility.Visible;
            return;
        }

        // The shipped opt-in gate (P1) first: before an intact activation the control is UNCHECKED because U.S. detection is not running -- a state the
        // user has not chosen is never presented as a stored OFF, and an activation record that cannot be verified is said to be exactly that.
        string? note = view.Gate switch
        {
            Privon.UsProductIntegration.UsOptInGate.Unavailable =>
                "U.S. detection is unavailable because the official source data could not be verified.",
            Privon.UsProductIntegration.UsOptInGate.NotSelected =>
                "U.S. detection has not been enabled. U.S. detectors remain inactive until you enable this feature. Korean and Global detection continue to operate independently.",
            Privon.UsProductIntegration.UsOptInGate.Unverifiable when view.Editable =>
                "The U.S. detection enablement record could not be verified, so U.S. detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew.",
            Privon.UsProductIntegration.UsOptInGate.Unverifiable =>
                "The U.S. detection enablement record could not be verified or was written by a newer version, so it cannot be changed. U.S. detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // With the shipped opt-in an open gate means U.S. detection was enabled earlier, so a damaged on/off record keeps it ON as a protective fallback (not "the default",
            // which is Off until enabled). Without the opt-in layer (legacy composition, gate NotGated) the original wording is kept unchanged.
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                view.Gate == Privon.UsProductIntegration.UsOptInGate.OptedIn
                    ? "U.S. detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. U.S. detection is Off by default until you enable it."
                    : "The saved country setting could not be verified, so the default (on) applies.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                view.Gate == Privon.UsProductIntegration.UsOptInGate.OptedIn
                    ? "A U.S. on/off setting saved by a newer version exists and cannot be changed. Because U.S. detection was enabled earlier, it stays on as a protective fallback."
                    : "A country setting saved by a newer version exists and cannot be changed. The default (on) applies.",
            _ => null,
        };
        _unitedStatesNote.Text = note ?? string.Empty;
        _unitedStatesNote.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
    }

    // PRIVON 0.4.1 -- the Japan control. Unchecked until an intact activation exists; a record that cannot be verified is said to be exactly that.
    private void RenderJapan(JapanChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _japanToggle.Visibility = Visibility.Collapsed;
            _japanNote.Visibility = Visibility.Collapsed;
            return;
        }

        _japanToggle.Visibility = Visibility.Visible;
        _japanToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _japanToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _japanNote.Text = "The current Japan detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _japanNote.Visibility = Visibility.Visible;
            return;
        }

        string? note = view.Gate switch
        {
            Privon.JpProductIntegration.JpOptInGate.NotSelected =>
                "Japan detection has not been enabled, or no verified enablement record was found. Japan detectors remain inactive until you enable this feature.",
            Privon.JpProductIntegration.JpOptInGate.Unverifiable when view.Editable =>
                "The Japan detection enablement record could not be verified, so Japan detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Privon.JpProductIntegration.JpOptInGate.Unverifiable =>
                "The Japan detection enablement record could not be verified or was written by a newer version, so it cannot be changed. Japan detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // This point is reached only with an intact activation (the gate is open). A damaged on/off record then keeps the pack ON as a protective fallback; that is NOT
            // the default state of Japan detection, which is Off until the user enables it (see the NotSelected note above).
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                "Japan detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. Japan detection is Off by default until you enable it.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                "A Japan on/off setting saved by a newer version exists and cannot be changed. Because Japan detection was enabled earlier, it stays on as a protective fallback.",
            _ => null,
        };
        _japanNote.Text = note is null ? JapanNotRetroactiveNote : note + " " + JapanNotRetroactiveNote;
        _japanNote.Visibility = Visibility.Visible;
    }

    // PRIVON 0.4.2 -- the United Kingdom control. Unchecked until an intact activation exists; a record that cannot be verified is said to be exactly that.
    private void RenderUk(UkChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _ukToggle.Visibility = Visibility.Collapsed;
            _ukNote.Visibility = Visibility.Collapsed;
            return;
        }

        _ukToggle.Visibility = Visibility.Visible;
        _ukToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _ukToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _ukNote.Text = "The current United Kingdom detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _ukNote.Visibility = Visibility.Visible;
            return;
        }

        string? note = view.Gate switch
        {
            Privon.UkProductIntegration.UkOptInGate.NotSelected =>
                "United Kingdom detection has not been enabled, or no verified enablement record was found. UK detectors remain inactive until you enable this feature.",
            Privon.UkProductIntegration.UkOptInGate.Unverifiable when view.Editable =>
                "The United Kingdom detection enablement record could not be verified, so UK detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Privon.UkProductIntegration.UkOptInGate.Unverifiable =>
                "The United Kingdom detection enablement record could not be verified or was written by a newer version, so it cannot be changed. UK detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // Reached only with an intact activation (the gate is open): a damaged on/off record keeps the pack ON as a protective fallback.
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                "United Kingdom detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. UK detection is Off by default until you enable it.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                "A United Kingdom on/off setting saved by a newer version exists and cannot be changed. Because UK detection was enabled earlier, it stays on as a protective fallback.",
            _ => null,
        };
        _ukNote.Text = note is null ? UkNotRetroactiveNote : note + " " + UkNotRetroactiveNote;
        _ukNote.Visibility = Visibility.Visible;
    }

    // PRIVON 0.4.3 -- the Brazil control. Unchecked until an intact activation exists; a record that cannot be verified is said to be exactly that.
    private void RenderBr(BrChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _brToggle.Visibility = Visibility.Collapsed;
            _brNote.Visibility = Visibility.Collapsed;
            return;
        }

        _brToggle.Visibility = Visibility.Visible;
        _brToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _brToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _brNote.Text = "The current Brazil detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _brNote.Visibility = Visibility.Visible;
            return;
        }

        string? note = view.Gate switch
        {
            Privon.BrProductIntegration.BrOptInGate.NotSelected =>
                "Brazil detection has not been enabled, or no verified enablement record was found. Brazil detectors remain inactive until you enable this feature.",
            Privon.BrProductIntegration.BrOptInGate.Unverifiable when view.Editable =>
                "The Brazil detection enablement record could not be verified, so Brazil detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Privon.BrProductIntegration.BrOptInGate.Unverifiable =>
                "The Brazil detection enablement record could not be verified or was written by a newer version, so it cannot be changed. Brazil detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // Reached only with an intact activation (the gate is open): a damaged on/off record keeps the pack ON as a protective fallback.
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                "Brazil detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. Brazil detection is Off by default until you enable it.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                "A Brazil on/off setting saved by a newer version exists and cannot be changed. Because Brazil detection was enabled earlier, it stays on as a protective fallback.",
            _ => null,
        };
        _brNote.Text = note is null ? BrNotRetroactiveNote : note + " " + BrNotRetroactiveNote;
        _brNote.Visibility = Visibility.Visible;
    }

    // PRIVON 0.4.4 -- the India control. Unchecked until an intact activation exists; a record that cannot be verified is said to be exactly that.
    private void RenderIn(InChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _inToggle.Visibility = Visibility.Collapsed;
            _inNote.Visibility = Visibility.Collapsed;
            return;
        }

        _inToggle.Visibility = Visibility.Visible;
        _inToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _inToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _inNote.Text = "The current India detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _inNote.Visibility = Visibility.Visible;
            return;
        }

        string? note = view.Gate switch
        {
            Privon.InProductIntegration.InOptInGate.NotSelected =>
                "India detection has not been enabled, or no verified enablement record was found. India detectors remain inactive until you enable this feature.",
            Privon.InProductIntegration.InOptInGate.Unverifiable when view.Editable =>
                "The India detection enablement record could not be verified, so India detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Privon.InProductIntegration.InOptInGate.Unverifiable =>
                "The India detection enablement record could not be verified or was written by a newer version, so it cannot be changed. India detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // Reached only with an intact activation (the gate is open): a damaged on/off record keeps the pack ON as a protective fallback.
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                "India detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. India detection is Off by default until you enable it.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                "An India on/off setting saved by a newer version exists and cannot be changed. Because India detection was enabled earlier, it stays on as a protective fallback.",
            _ => null,
        };
        _inNote.Text = note is null ? InNotRetroactiveNote : note + " " + InNotRetroactiveNote;
        _inNote.Visibility = Visibility.Visible;
    }

    // PRIVON 0.4.5 -- the Canada control. Unchecked until an intact activation exists; a record that cannot be verified is said to be exactly that.
    private void RenderCa(CaChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _caToggle.Visibility = Visibility.Collapsed;
            _caNote.Visibility = Visibility.Collapsed;
            return;
        }

        _caToggle.Visibility = Visibility.Visible;
        _caToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _caToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _caNote.Text = "The current Canada detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _caNote.Visibility = Visibility.Visible;
            return;
        }

        string? note = view.Gate switch
        {
            Privon.CaProductIntegration.CaOptInGate.NotSelected =>
                "Canada detection has not been enabled, or no verified enablement record was found. Canada detectors remain inactive until you enable this feature.",
            Privon.CaProductIntegration.CaOptInGate.Unverifiable when view.Editable =>
                "The Canada detection enablement record could not be verified, so Canada detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Privon.CaProductIntegration.CaOptInGate.Unverifiable =>
                "The Canada detection enablement record could not be verified or was written by a newer version, so it cannot be changed. Canada detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // Reached only with an intact activation (the gate is open): a damaged on/off record keeps the pack ON as a protective fallback.
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                "Canada detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. Canada detection is Off by default until you enable it.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                "An Canada on/off setting saved by a newer version exists and cannot be changed. Because Canada detection was enabled earlier, it stays on as a protective fallback.",
            _ => null,
        };
        _caNote.Text = note is null ? CaNotRetroactiveNote : note + " " + CaNotRetroactiveNote;
        _caNote.Visibility = Visibility.Visible;
    }

    // PRIVON 0.4.6 -- the Australia control. Unchecked until an intact activation exists; a record that cannot be verified is said to be exactly that.
    private void RenderAu(AuChoiceView? view, bool countryUnreadable = false)
    {
        if (view is null)
        {
            _auToggle.Visibility = Visibility.Collapsed;
            _auNote.Visibility = Visibility.Collapsed;
            return;
        }

        _auToggle.Visibility = Visibility.Visible;
        _auToggle.IsChecked = countryUnreadable ? (bool?)null : view.Enabled;   // indeterminate: the state could not be read, so it is neither shown on nor off
        _auToggle.IsEnabled = view.Editable;

        if (countryUnreadable)
        {
            _auNote.Text = "The current Australia detection setting could not be read, so its state cannot be confirmed. The control is read-only until the settings can be read again.";
            _auNote.Visibility = Visibility.Visible;
            return;
        }

        string? note = view.Gate switch
        {
            Privon.AuProductIntegration.AuOptInGate.NotSelected =>
                "Australia detection has not been enabled, or no verified enablement record was found. Australia detectors remain inactive until you enable this feature.",
            Privon.AuProductIntegration.AuOptInGate.Unverifiable when view.Editable =>
                "The Australia detection enablement record could not be verified, so Australia detection is off. This is not a choice you made; it is an unverified state. Enabling it again will record it anew. Enablement records can be kept in a file shared with another country's setting; saving over a damaged file replaces that file as a whole.",
            Privon.AuProductIntegration.AuOptInGate.Unverifiable =>
                "The Australia detection enablement record could not be verified or was written by a newer version, so it cannot be changed. Australia detection is off.",
            _ => null,
        } ?? view.Basis switch
        {
            // Reached only with an intact activation (the gate is open): a damaged on/off record keeps the pack ON as a protective fallback.
            Privon.Storage.CountryChoiceState.Corrupt or Privon.Storage.CountryChoiceState.Unauthenticated =>
                "Australia detection was enabled earlier, but its saved on/off setting could not be verified, so it stays on as a protective fallback. This is not confirmed as your own choice. Australia detection is Off by default until you enable it.",
            Privon.Storage.CountryChoiceState.UnknownVersion =>
                "An Australia on/off setting saved by a newer version exists and cannot be changed. Because Australia detection was enabled earlier, it stays on as a protective fallback.",
            _ => null,
        };
        _auNote.Text = note is null ? AuNotRetroactiveNote : note + " " + AuNotRetroactiveNote;
        _auNote.Visibility = Visibility.Visible;
    }

    // PRIVON 0.3.1 Gate E5G.1C -- no registry path, manifest content, or other internal mechanics
    // ever reaches this text; each readiness maps to one short, generic status line. The two action
    // buttons are each visible ONLY for the one readiness they are meaningful for -- Ready/
    // ForeignBlocked/OrphanBlocked/Failed show neither (no adopt/delete/silent-repair action exists
    // for any of those).
    private void RenderChromeSection(NativeMessagingRegistrationReadiness readiness)
    {
        // PRIVON 0.3.2 Gate 032-C2 -- Fresh/Ready/OwnedNeedsRepair now use ordinary-user connection
        // language ("connected"/"not connected"/"connection needs updating") instead of Setup/Repair
        // terminology. ForeignBlocked/OrphanBlocked/default wording is UNCHANGED (section 7: existing
        // diagnostic wording may remain).
        _chromeStatusText.Text = readiness switch
        {
            NativeMessagingRegistrationReadiness.Fresh => "Chrome: not connected",
            NativeMessagingRegistrationReadiness.Ready => "Chrome: connected",
            NativeMessagingRegistrationReadiness.OwnedNeedsRepair => "Chrome: connection needs updating",
            NativeMessagingRegistrationReadiness.ForeignBlocked => "Chrome: blocked (already used by another program)",
            NativeMessagingRegistrationReadiness.OrphanBlocked => "Chrome: blocked (conflicting file present)",
            _ => "Chrome: unavailable",
        };

        _chromeSetupButton.Visibility = readiness == NativeMessagingRegistrationReadiness.Fresh
            ? Visibility.Visible : Visibility.Collapsed;
        _chromeRepairButton.Visibility = readiness == NativeMessagingRegistrationReadiness.OwnedNeedsRepair
            ? Visibility.Visible : Visibility.Collapsed;
    }

    // PRIVON 0.3.1 Chrome-only remediation: release scope overrides underlying Edge readiness.
    private void RenderEdgeSection(NativeMessagingRegistrationReadiness readiness)
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Edge))
        {
            _edgeStatusText.Text = "Edge: unavailable";
            _edgeSetupButton.Visibility = Visibility.Collapsed;
            _edgeRepairButton.Visibility = Visibility.Collapsed;
            return;
        }

        _edgeStatusText.Text = readiness switch
        {
            NativeMessagingRegistrationReadiness.Fresh => "Edge: not set up",
            NativeMessagingRegistrationReadiness.Ready => "Edge: ready",
            NativeMessagingRegistrationReadiness.OwnedNeedsRepair => "Edge: needs repair",
            NativeMessagingRegistrationReadiness.ForeignBlocked => "Edge: blocked (already used by another program)",
            NativeMessagingRegistrationReadiness.OrphanBlocked => "Edge: blocked (conflicting file present)",
            _ => "Edge: unavailable",
        };

        _edgeSetupButton.Visibility = readiness == NativeMessagingRegistrationReadiness.Fresh
            ? Visibility.Visible : Visibility.Collapsed;
        _edgeRepairButton.Visibility = readiness == NativeMessagingRegistrationReadiness.OwnedNeedsRepair
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RaiseAddException()
    {
        var selectedType = _typePhone.IsChecked == true ? PiiType.Phone : PiiType.Email;
        AddExceptionRequested?.Invoke(this, new AddExceptionRequest(selectedType, _valueBox.Text));
    }

    private void RaiseDeleteSelected()
    {
        if (_exceptionList.SelectedItem is ExceptionListItem item)
        {
            DeleteExceptionRequested?.Invoke(this, item.Value);
        }
    }

    private void ConfirmThenRaise(string question, Action raise)
    {
        var result = System.Windows.MessageBox.Show(this, KoreanText.Show(question), "PRIVON", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result == MessageBoxResult.Yes)
        {
            raise();
        }
    }

    // Wraps a UserExceptionValue for ListBox display -- ToString projects only PiiType, never the
    // canonical value, matching this window's own explicit product-decision override below.
    private sealed class ExceptionListItem(UserExceptionValue value)
    {
        public UserExceptionValue Value { get; } = value;

        // PRIVON v0.2.1 Gate 3C EXPLICIT_PRODUCT_DECISION: this IS the authorized explicit Settings
        // exception-management list -- the ONE place this codebase deliberately displays the
        // registered canonical value (see SettingsCoordinator's own class doc / this Gate's own
        // EXCEPTION_LIST_DISPLAY instruction). Every other diagnostic/log/error/title surface in
        // this codebase continues to withhold it.
        public override string ToString() => $"{Value.PiiType}: {Value.CanonicalValue.Value}";
    }
}
