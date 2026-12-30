namespace Privon.App;

/// <summary>
/// Phase 3C STEP40 -- the only production implementation of <see cref="ITrayIconSurface"/>.
///
/// TRAY_MECHANISM (Phase 3C STEP39.1's deliberately-left-open implementation choice, resolved
/// here): <see cref="System.Windows.Forms.NotifyIcon"/>, via the SDK's built-in
/// <c>UseWindowsForms</c> framework reference -- no NuGet package, no new project, no new project
/// reference (see <c>Privon.App.csproj</c>). Chosen over a hand-rolled <c>Shell_NotifyIcon</c>
/// P/Invoke implementation because it is dramatically smaller and less risky for a pure UI-chrome
/// concern: a raw implementation would need its own message-only-window class registration,
/// <c>WM_TASKBARCREATED</c>/custom-message handling, icon-handle lifetime management, and
/// <c>TrackPopupMenu</c> plumbing for even a single-item context menu -- none of which is a
/// security-sensitive OS-integration boundary the way clipboard/foreground-target/session-lock
/// P/Invoke is elsewhere in this codebase (which remains hand-rolled for exactly that reason).
/// <see cref="System.Windows.Forms.Application"/> is never referenced anywhere in this file --
/// only <see cref="NotifyIcon"/>/<see cref="ContextMenuStrip"/>/<see cref="ToolStripMenuItem"/>
/// are used, so no ambiguity with <see cref="System.Windows.Application"/> (WPF) arises; this
/// file's own <c>using</c> list intentionally does not include <c>System.Windows</c>.
///
/// No separate <c>System.Windows.Forms.Application.Run()</c> message loop is started -- the
/// underlying native window <see cref="NotifyIcon"/> creates internally shares the same OS message
/// queue as whatever thread constructs it, which in production is WPF's own main STA thread
/// (already pumped by <see cref="System.Windows.Threading.Dispatcher"/>) -- a common, working
/// technique for hosting a WinForms tray icon inside a WPF application.
///
/// PRIVON 0.3.2 Gate 032-B1: <see cref="Icon"/> now uses the official PRIVON PV icon, loaded via
/// <see cref="BrandResources.LoadTrayIcon"/> from this assembly's own embedded
/// <c>Assets\privon.ico</c> resource -- never <see cref="SystemIcons.Application"/>, never a
/// filesystem path, never a temp-extracted file. That call constructs a real <see cref="Icon"/>
/// instance owning an unmanaged GDI handle distinct from the shared system icon it replaces, so
/// this type now owns and disposes it (<see cref="_brandIcon"/>) exactly like every other
/// disposable field below.
///
/// Phase 0.2I adds exactly one more menu item -- a checkable "Launch at Windows Startup" toggle,
/// placed above a separator from the pre-existing Exit item -- and nothing else; still no
/// dashboard, no settings window.
///
/// PRIVON v0.2.1 Gate 3C adds exactly one more menu item -- "Settings..." -- placed above the same
/// separator, alongside the auto-start toggle, so the destructive Exit command stays visually
/// isolated below its own separator. No new tray icon, no new process/launcher -- opening Settings
/// routes through the SAME <see cref="PrivonAppUiBridge"/>-owned dispatcher hand-off as every other
/// tray command here.
/// </summary>
internal sealed class WinFormsTrayIconSurface : ITrayIconSurface, IProtectionStatusSurface, IUsReadinessSurface, IJapanReadinessSurface, IUkReadinessSurface, IBrReadinessSurface, IInReadinessSurface, ICaReadinessSurface, IAuReadinessSurface, IRestorationTraySurface, IConnectionTraySurface, ILifetimeTraySurface
{
    private readonly Icon _brandIcon;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _autoStartItem;
    private readonly ToolStripMenuItem _exitItem;
    private readonly ToolStripMenuItem _usReadinessItem;
    private readonly ToolStripSeparator _usReadinessSeparator;
    private readonly ToolStripMenuItem _japanReadinessItem;
    private readonly ToolStripMenuItem _ukReadinessItem;
    private readonly ToolStripMenuItem _brReadinessItem;
    private readonly ToolStripMenuItem _inReadinessItem;
    private readonly ToolStripMenuItem _caReadinessItem;
    private readonly ToolStripMenuItem _auReadinessItem;
    // 0.6.1: the seven country lines sit under one entry, so the commands do not move down with every pack that is offered.
    private readonly ToolStripMenuItem _countriesItem = new() { Visible = false };
    // The lines are folded, so a state that needs looking at is also said on the entry that holds them.
    private readonly HashSet<ToolStripMenuItem> _needsLook = [];
    private string _usReadinessDetail = string.Empty;
    private bool _disposed;

    // 0.5.0 restoration and pause commands.
    private readonly ToolStripMenuItem _restoreItem = new();
    private readonly ToolStripMenuItem _undoItem = new();
    private readonly ToolStripMenuItem _protectItem = new();
    private readonly ToolStripMenuItem _protectNameItem = new();
    private readonly ToolStripMenuItem _protectAddressItem = new();
    private readonly ToolStripMenuItem _forgetItem = new();
    private readonly ToolStripMenuItem _replaceClipboardItem = new();
    private readonly ToolStripMenuItem _lifetimeItem = new();
    private readonly ToolStripMenuItem _pauseItem = new();
    private readonly ToolStripMenuItem _connectionsItem = new();
    private readonly ToolStripMenuItem _protectedCopyItem = new();
    private readonly ToolStripMenuItem _exportItem = new();
    private readonly ToolStripMenuItem _claudeItem = new();
    private bool _paused;
    private string _statusTooltip = "PRIVON — Running";
    // The English wording of the lines other code sets, drawn again in the chosen language each time the menu opens.
    private readonly Dictionary<ToolStripMenuItem, (string Text, string? Detail)> _english = [];

    private void SetLine(ToolStripMenuItem item, string text, string? detail = null)
    {
        _english[item] = (text, detail);
        item.Text = KoreanText.Show(text);
        if (detail is not null) item.ToolTipText = KoreanText.Show(detail);
    }

    // NotifyIcon has ONE balloon click event. It must reach ChromeReconnectNotificationClicked only when the balloon that was
    // clicked is the Chrome reconnect one; a protection warning must never be read as "the user chose to reconnect Chrome".
    private bool _lastBalloonIsChromeReconnect;

    public WinFormsTrayIconSurface()
    {
        _settingsItem = new ToolStripMenuItem("Settings...");
        _settingsItem.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);

        // CheckOnClick is deliberately false -- the coordinator, not this menu item itself, decides
        // the final checked state AFTER a real enable/disable attempt actually succeeds or fails
        // (see ITrayIconSurface.SetAutoStartChecked's own doc). If CheckOnClick were true, WinForms
        // would flip the visual checkbox the instant the user clicks, before any registry attempt
        // ever ran -- exactly the "표시가 거짓으로 성공을 주장" failure mode the 0.2I contract
        // forbids.
        _autoStartItem = new ToolStripMenuItem("Launch at Windows Startup") { CheckOnClick = false };
        _autoStartItem.Click += (_, _) => AutoStartToggleRequested?.Invoke(this, EventArgs.Empty);

        _exitItem = new ToolStripMenuItem("Exit");
        _exitItem.Click += (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty);

        // U.S. detector readiness (explicit opt-in only). Hidden until a presentation is set, so a shipped launch -- which never sets one -- shows
        // exactly the menu it always did. Clicking it shows the longer detail once, as an INFO balloon the user asked for; it never touches the
        // tooltip or the warning balloon, which belong to the protection status.
        _usReadinessItem = new ToolStripMenuItem("") { Visible = false };
        _usReadinessItem.Click += (_, _) => ShowUsReadinessDetail();
        _usReadinessSeparator = new ToolStripSeparator { Visible = false };

        // Japan saved-state line (offered only when the composition serves a Japan pack). Hidden until a presentation is set. Menu text and tooltip only: it has no
        // click action and never raises a balloon.
        _japanReadinessItem = new ToolStripMenuItem("") { Visible = false };

        // United Kingdom saved-state line (offered only when the composition serves a UK pack): hidden until a presentation is set, menu text and tooltip only.
        _ukReadinessItem = new ToolStripMenuItem("") { Visible = false };

        // Brazil saved-state line: same rules.
        _brReadinessItem = new ToolStripMenuItem("") { Visible = false };
        // India saved-state line: same rules.
        _inReadinessItem = new ToolStripMenuItem("") { Visible = false };
        // Canada saved-state line: same rules.
        _caReadinessItem = new ToolStripMenuItem("") { Visible = false };
        // Australia saved-state line: same rules.
        _auReadinessItem = new ToolStripMenuItem("") { Visible = false };

        _restoreItem.Click += (_, _) => RestoreRequested?.Invoke(this, EventArgs.Empty);
        _undoItem.Click += (_, _) => UndoRequested?.Invoke(this, EventArgs.Empty);
        _protectNameItem.Click += (_, _) => ProtectNameRequested?.Invoke(this, EventArgs.Empty);
        _protectAddressItem.Click += (_, _) => ProtectAddressRequested?.Invoke(this, EventArgs.Empty);
        _forgetItem.Click += (_, _) => ForgetRequested?.Invoke(this, EventArgs.Empty);
        _replaceClipboardItem.Click += (_, _) => ReplaceClipboardRequested?.Invoke(this, EventArgs.Empty);
        _lifetimeItem.Click += (_, _) => LifetimeRequested?.Invoke(this, EventArgs.Empty);
        _pauseItem.Click += (_, _) => PauseToggleRequested?.Invoke(this, EventArgs.Empty);
        _protectItem.DropDownItems.Add(_protectNameItem);
        _protectItem.DropDownItems.Add(_protectAddressItem);

        _menu = new ContextMenuStrip();
        _menu.Opening += (_, _) =>
        {
            ApplyMenuText();
            UsReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
            JapanReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
            UkReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
            BrReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
            InReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
            CaReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
            AuReadinessRefreshRequested?.Invoke(this, EventArgs.Empty);
        };
        // 0.6.1: what is still held comes first; then the country lines, folded.
        _menu.Items.Add(_lifetimeItem);
        _menu.Items.Add(new ToolStripSeparator());
        foreach (var line in new[] { _usReadinessItem, _japanReadinessItem, _ukReadinessItem, _brReadinessItem, _inReadinessItem, _caReadinessItem, _auReadinessItem })
            _countriesItem.DropDownItems.Add(line);
        _menu.Items.Add(_countriesItem);
        _menu.Items.Add(_usReadinessSeparator);
        _menu.Items.Add(_restoreItem);
        _menu.Items.Add(_undoItem);
        _menu.Items.Add(_protectItem);
        _menu.Items.Add(_replaceClipboardItem);
        _menu.Items.Add(_forgetItem);
        _menu.Items.Add(_pauseItem);
        _protectedCopyItem.Click += (_, _) => ProtectedCopyRequested?.Invoke(this, EventArgs.Empty);
        _exportItem.Click += (_, _) => ExportRequested?.Invoke(this, EventArgs.Empty);
        _claudeItem.Click += (_, _) => ClaudeConnectionRequested?.Invoke(this, EventArgs.Empty);
        _connectionsItem.DropDownItems.Add(_protectedCopyItem);
        _connectionsItem.DropDownItems.Add(_exportItem);
        _connectionsItem.DropDownItems.Add(_claudeItem);
        _menu.Items.Add(_connectionsItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_settingsItem);
        ApplyMenuText();
        _menu.Items.Add(_autoStartItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_exitItem);

        _brandIcon = BrandResources.LoadTrayIcon();

        _icon = new NotifyIcon
        {
            Icon = _brandIcon,
            Text = "PRIVON — Running",
            ContextMenuStrip = _menu,
            Visible = false,
        };

        // PRIVON 0.3.2 Gate 032-C2 -- the reconnect notification's click is the ONE authorized
        // trigger for ChromeReconnectNotificationClicked; NotifyIcon.BalloonTipClicked is the real
        // WinForms mechanism for that. No other NotifyIcon event is wired to it.
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_lastBalloonIsChromeReconnect) ChromeReconnectNotificationClicked?.Invoke(this, EventArgs.Empty);
        };
    }

    public event EventHandler? ProtectedCopyRequested;

    public event EventHandler? ExportRequested;

    public event EventHandler? ClaudeConnectionRequested;

    public event EventHandler? RestoreRequested;
    public event EventHandler? UndoRequested;
    public event EventHandler? ProtectNameRequested;
    public event EventHandler? ProtectAddressRequested;
    public event EventHandler? ForgetRequested;
    public event EventHandler? PauseToggleRequested;
    public event EventHandler? LifetimeRequested;
    public event EventHandler? ReplaceClipboardRequested;

    private static string PausedTooltip => Ui.T("PRIVON — Paused: nothing is protected", "PRIVON — 일시정지: 보호하지 않음");

    // Re-read each time the menu opens, so a language change shows at once.
    private void ApplyMenuText()
    {
        _restoreItem.Text = Ui.T("Restore an AI answer...", "AI 답변 복원...");
        _undoItem.Text = Ui.T("Undo last protection...", "마지막 보호 되돌리기...");
        _protectItem.Text = Ui.T("Protect the copied text", "복사한 글도 보호");
        _protectNameItem.Text = Ui.T("as a name", "이름으로");
        _protectAddressItem.Text = Ui.T("as an address", "주소로");
        _forgetItem.Text = Ui.T("Forget session values now", "세션 값 지금 지우기");
        _replaceClipboardItem.Text = Ui.T("Replace the clipboard with protected text", "클립보드를 보호본으로 바꾸기");
        _lifetimeItem.Text = Ui.T("What remains, and how long...", "남아 있는 것과 수명...");
        _countriesItem.Text = CountriesText();
        _pauseItem.Text = _paused ? Ui.T("Resume protection", "보호 다시 시작") : Ui.T("Pause protection for 10 minutes", "10분 동안 보호 일시정지");
        _connectionsItem.Text = Ui.T("AI tools and files", "AI 도구·파일");
        _protectedCopyItem.Text = Ui.T("Make a protected copy of a folder...", "폴더의 보호 사본 만들기...");
        _exportItem.Text = Ui.T("Export a protected copy with your values...", "보호 사본을 값을 되돌려 내보내기...");
        _claudeItem.Text = Ui.T("Claude Code connection...", "Claude Code 연결...");
        _settingsItem.Text = Ui.T("Settings...", "설정...");
        _exitItem.Text = Ui.T("Exit", "종료");
        foreach (var (item, line) in _english) SetLine(item, line.Text, line.Detail);
    }

    private string CountriesText() =>
        _needsLook.Count == 0 ? Ui.T("Country detection", "국가별 검출") : Ui.T("Country detection (check)", "국가별 검출 (확인 필요)");

    private void ShowCountryLine(ToolStripMenuItem item, bool needsLook)
    {
        if (needsLook) _needsLook.Add(item);
        else _needsLook.Remove(item);
        item.Visible = true;
        _countriesItem.Text = CountriesText();
        _countriesItem.Visible = true;
        _usReadinessSeparator.Visible = true;
    }

    public void SetPaused(bool paused)
    {
        if (_disposed) return;
        _paused = paused;
        _icon.Text = paused ? PausedTooltip : _statusTooltip;
        ApplyMenuText();
    }

    public void ShowNotice(string message, bool warning)
    {
        if (_disposed || string.IsNullOrEmpty(message)) return;
        _lastBalloonIsChromeReconnect = false;
        _icon.ShowBalloonTip(10000, "PRIVON", message, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);
    }

    public event EventHandler? ExitRequested;
    public event EventHandler? AutoStartToggleRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler? ChromeReconnectNotificationClicked;
    public event EventHandler? UsReadinessRefreshRequested;
    public event EventHandler? JapanReadinessRefreshRequested;
    public event EventHandler? UkReadinessRefreshRequested;
    public event EventHandler? BrReadinessRefreshRequested;

    public event EventHandler? InReadinessRefreshRequested;

    public event EventHandler? CaReadinessRefreshRequested;
    public event EventHandler? AuReadinessRefreshRequested;

    public void Show()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _icon.Visible = true;
    }

    public void SetAutoStartState(AutoStartState state)
    {
        SetLine(_autoStartItem, AutoStartPresentation.MenuText(state));
        _autoStartItem.Enabled = AutoStartPresentation.CanToggle(state);
    }

    public void ShowAutoStartPathNotification(AutoStartState state)
    {
        if (AutoStartPresentation.ComposeNotification(state, _lastBalloonIsChromeReconnect) is { } text)
            _icon.ShowBalloonTip(10000, "PRIVON", KoreanText.Show(text), ToolTipIcon.Info);
    }

    public void SetAutoStartChecked(bool isChecked)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _autoStartItem.Checked = isChecked;
    }

    // PRIVON 0.3.2 Gate 032-C2 -- non-technical copy only (section 8): never "Native Messaging",
    // "registry", "manifest", "host", "Setup", or "Repair". ToolTipIcon.Info only -- never a warning/
    // error icon, since this is routine guidance, not a fault.
    public void ShowChromeReconnectNotification()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lastBalloonIsChromeReconnect = true;
        _icon.ShowBalloonTip(10000, "PRIVON", KoreanText.Show(AutoStartPresentation.ChromeReconnectNotice), ToolTipIcon.Info);
    }

    // Protection status (every launch). The tooltip is bounded because
    // NotifyIcon.Text throws above 63 characters. The warning uses the warning icon and is not clickable for any action.
    public void SetProtectionStatus(ProtectionStatusPresentation presentation, bool notify)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        string tooltip = KoreanText.Show(presentation.Tooltip);
        _statusTooltip = tooltip.Length <= ProtectionStatusPresenter.MaxTooltipLength
            ? tooltip
            : tooltip[..ProtectionStatusPresenter.MaxTooltipLength];
        _icon.Text = _paused ? PausedTooltip : _statusTooltip;

        if (notify)
        {
            _lastBalloonIsChromeReconnect = false;
            _icon.ShowBalloonTip(10000, "PRIVON", KoreanText.Show(presentation.Detail), ToolTipIcon.Warning);
        }
    }

    /// <summary>Deterministic disposal -- sets <c>Visible = false</c> BEFORE disposing so the icon
    /// is removed from the shell rather than left as a stale "ghost" entry (a well-known
    /// <see cref="NotifyIcon"/> pitfall when a process exits without doing this). Idempotent; safe
    /// to call even if <see cref="Show"/> was never called.</summary>
    // U.S. readiness line (explicit opt-in only; the shipped composition never calls this). Menu text only: no tooltip change, no balloon.
    public void SetUsReadiness(UsReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_usReadinessItem, presentation.MenuText, presentation.Detail);
        _usReadinessDetail = presentation.Detail;
        ShowCountryLine(_usReadinessItem, presentation.Kind is UsReadinessKind.Unknown or UsReadinessKind.Partial
            or UsReadinessKind.Unverifiable or UsReadinessKind.Unavailable);
    }

    // Japan saved-state line (offered only with a Japan pack). Menu text and tooltip only: no balloon, no click action, no change to the protection tooltip.
    public void SetJapanReadiness(JapanReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_japanReadinessItem, presentation.MenuText, presentation.Detail);
        ShowCountryLine(_japanReadinessItem, presentation.Kind is JapanReadinessKind.ActivationUnverified or JapanReadinessKind.Unknown);
    }

    // United Kingdom saved-state line (offered only with a UK pack). Menu text and tooltip only: no balloon, no click action, no change to the protection tooltip.
    public void SetUkReadiness(UkReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_ukReadinessItem, presentation.MenuText, presentation.Detail);
        ShowCountryLine(_ukReadinessItem, presentation.Kind is UkReadinessKind.ActivationUnverified or UkReadinessKind.Unknown);
    }

    // Brazil saved-state line (offered only with a Brazil pack). Menu text and tooltip only: no balloon, no click action, no change to the protection tooltip.
    public void SetBrReadiness(BrReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_brReadinessItem, presentation.MenuText, presentation.Detail);
        ShowCountryLine(_brReadinessItem, presentation.Kind is BrReadinessKind.ActivationUnverified or BrReadinessKind.Unknown);
    }

    // India saved-state line (offered only with a India pack). Menu text and tooltip only: no balloon, no click action, no change to the protection tooltip.
    public void SetInReadiness(InReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_inReadinessItem, presentation.MenuText, presentation.Detail);
        ShowCountryLine(_inReadinessItem, presentation.Kind is InReadinessKind.ActivationUnverified or InReadinessKind.Unknown);
    }

    // Canada saved-state line (offered only with a Canada pack). Menu text and tooltip only: no balloon, no click action, no change to the protection tooltip.
    public void SetCaReadiness(CaReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_caReadinessItem, presentation.MenuText, presentation.Detail);
        ShowCountryLine(_caReadinessItem, presentation.Kind is CaReadinessKind.ActivationUnverified or CaReadinessKind.Unknown);
    }

    // Australia saved-state line (offered only with an Australia pack). Menu text and tooltip only: no balloon, no click action, no change to the protection tooltip.
    public void SetAuReadiness(AuReadinessPresentation presentation)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(presentation);

        SetLine(_auReadinessItem, presentation.MenuText, presentation.Detail);
        ShowCountryLine(_auReadinessItem, presentation.Kind is AuReadinessKind.ActivationUnverified or AuReadinessKind.Unknown);
    }

    private void ShowUsReadinessDetail()
    {
        if (_disposed || _usReadinessDetail.Length == 0) return;
        _lastBalloonIsChromeReconnect = false;
        _icon.ShowBalloonTip(10000, "PRIVON", KoreanText.Show(_usReadinessDetail), ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _icon.Visible = false;
        _icon.Dispose();
        _brandIcon.Dispose();
        _menu.Dispose();
        _settingsItem.Dispose();
        _autoStartItem.Dispose();
        _exitItem.Dispose();
        _countriesItem.Dispose();
        _usReadinessItem.Dispose();
        _japanReadinessItem.Dispose();
        _ukReadinessItem.Dispose();
        _brReadinessItem.Dispose();
        _inReadinessItem.Dispose();
        _caReadinessItem.Dispose();
        _auReadinessItem.Dispose();
        _usReadinessSeparator.Dispose();
        _restoreItem.Dispose();
        _undoItem.Dispose();
        _protectItem.Dispose();
        _protectNameItem.Dispose();
        _protectAddressItem.Dispose();
        _forgetItem.Dispose();
        _pauseItem.Dispose();
        _protectedCopyItem.Dispose();
        _exportItem.Dispose();
        _claudeItem.Dispose();
        _connectionsItem.Dispose();
    }
}
