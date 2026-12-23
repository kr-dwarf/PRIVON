using Privon.Detection;

namespace Privon.App;

/// <summary>
/// PRIVON v0.2.1 Gate 3C -- the plain-CLR controller that owns the Settings UI's singleton-window
/// lifecycle and wires every user-intent event a real <see cref="ISettingsSurface"/> raises through
/// to the App-owned mutation services, mirroring <see cref="DecisionPromptCoordinator"/>'s own
/// proven ownership style exactly: that type owns BOTH "one current prompt" lifecycle AND the
/// actual <c>ProtectAllRequested -&gt; resolver</c> wiring (see <see cref="DecisionPromptCoordinator.RunProtectAllAsync"/>)
/// -- this type is the direct Settings-side analogue, wiring toggle/add/delete/reset requests
/// through to <see cref="ProtectionCategorySettingsService"/>/<see cref="UserExceptionService"/>
/// instead of a resolver.
///
/// COORDINATOR_NOT_TRUTH: this type owns no persistence truth of its own (SOURCE_OF_TRUTH --
/// see <see cref="SettingsViewState"/>'s own doc) -- every mutation call is immediately followed by
/// a fresh <see cref="ProtectionCategorySettingsService.Load"/>/<see cref="UserExceptionService.List"/>
/// re-read, never a locally-cached copy.
///
/// ONE_CURRENT_SETTINGS_WINDOW (frozen for this Gate): at most one <see cref="ISettingsSurface"/>
/// is ever visible at a time. A second <see cref="ShowRequested"/> call while one is already open
/// activates the EXISTING surface (<see cref="ISettingsSurface.Activate"/>) -- it never constructs
/// a second one. Closing (however it happened) clears the tracked reference, so the NEXT
/// <see cref="ShowRequested"/> call constructs a genuinely fresh surface and reloads authoritative
/// state from scratch (REOPEN_RELOADS).
///
/// IMMEDIATE_SAVE / RELOAD_AFTER_WRITE (frozen for this Gate): every mutation -- toggle, Add,
/// Delete, Reset -- is a single synchronous service call, success or failure, followed
/// UNCONDITIONALLY by a fresh <see cref="RenderCurrentState"/> call. There is no staged/Apply-Save
/// UI state anywhere in this type: a failed mutation is caught here, surfaced via
/// <see cref="SettingsViewState.StatusMessage"/> on the SAME reload, and the reloaded state is
/// always whatever Storage actually now holds -- never a value this type merely hoped for (same
/// discipline already established by <see cref="PrivonAppUiBridge"/>'s own AUTO_START_UI_BINDING).
///
/// CANONICALIZATION (frozen for this Gate): <see cref="HandleAddException"/> is the ONLY place a
/// raw Add Exception value is ever interpreted -- it runs the real
/// <see cref="DetectionPipeline.Detect"/> over <see cref="AddExceptionRequest.RawValue"/> and
/// accepts the request ONLY when detection produced EXACTLY ONE candidate AND that candidate's
/// <see cref="DetectionCandidate.PiiType"/> equals <see cref="AddExceptionRequest.SelectedType"/> --
/// zero candidates, more than one candidate, and a type mismatch are each rejected with their own
/// distinct, generic, non-content-bearing <see cref="SettingsViewState.StatusMessage"/> (never the
/// raw entered value). <see cref="UserExceptionService.Add"/> is called with the candidate's OWN
/// <see cref="DetectionCandidate.Canonical"/> value -- never a UI-side re-normalization of
/// <see cref="AddExceptionRequest.RawValue"/>, which would violate this codebase's established
/// "Detection's own canonicalizers remain the sole normalization owner" precedent (see
/// <see cref="UserExceptionPolicyEvaluator"/>'s own IDENTITY doc).
///
/// CONCURRENCY: every public member here is invoked only from the single WPF Dispatcher thread in
/// production (a real <see cref="ISettingsSurface"/>'s own events all fire on that thread; the tray
/// SettingsRequested handoff is itself re-marshaled through <see cref="IDispatcherScheduler"/>
/// before ever reaching <see cref="ShowRequested"/> -- see <see cref="PrivonAppUiBridge"/>). No lock
/// is added here pre-emptively -- correctness comes from serialized dispatcher execution plus the
/// ONE_CURRENT_SETTINGS_WINDOW singleton, exactly like this Gate's own CONCURRENCY_CONTRACT
/// instruction states.
/// </summary>
// [PRIVON-AI-HANDOFF]
// ROLE: Plain-CLR owner of the one-window Settings lifecycle and UI-intent orchestration.
// TRUTH: Raw exception input is detected once; only one matching-type candidate reaches the mutation service.
// FROZEN: Persisted state is reloaded after synchronous mutations; degraded storage and transient status stay separate.
// THREADING: Production calls are dispatcher-serialized by UiBridge/WPF events; this type does not enforce affinity.
// DO_NOT: Cache preference truth, canonicalize in UI code, or add background persistence.
// NAVIGATE: PrivonAppUiBridge owns dispatch; the two Settings services own mutations.
internal sealed class SettingsCoordinator : IDisposable
{
    // PRIVON 0.4.9 -- a connection stores this executable's path; a temporary folder's path would soon point at nothing.
    internal const string TemporaryLocationMessage = "PRIVON is running from a temporary folder. Extract it to a permanent folder, then connect Chrome.";
    internal const string GenericFailureMessage = "The request could not be processed. Please try again.";
    internal const string NoCandidateMessage = "The value you entered could not be recognized. Please check it.";
    internal const string MultipleCandidateMessage = "Please enter only one value.";
    internal const string TypeMismatchMessage = "The value does not match the selected type.";
    internal const string CountryChoiceFailureMessage = "Could not save the country setting. The setting shown is what could be read from storage just now; it may differ from what you asked for.";
    // G5-R2-01 -- shown INSTEAD of CountryChoiceFailureMessage when a country save failed and the settings then could not be read back at all. SettingsWindow keys its
    // "cannot be confirmed" notes on this exact value.
    internal const string CountrySettingsUnreadableMessage = "Could not save the country setting, and the country settings could not be read back just now. Their current state cannot be confirmed.";
    // CD-1 -- the OTHER case: the save succeeded (it was read back and verified when it was made) but the settings could not be read again for the redraw. Distinct from the
    // message above: here the change WAS stored. SettingsWindow treats both messages as "state cannot be confirmed".
    internal const string CountrySavedUnreadableMessage = "The country setting was saved, but the country settings could not be read back just now. Their current state cannot be confirmed.";
    internal const string MasterKeyUnavailableBanner =
        "Saved settings are currently unavailable.\nRunning with protective defaults.";

    private readonly ProtectionCategorySettingsService _categoryService;
    private readonly ReplacementLanguageService? _replacementLanguage;
    private readonly UiLanguageService? _uiLanguage;

    /// <summary>0.5.0: the screen language changed, so text drawn elsewhere (tray) is drawn again.</summary>
    public event EventHandler? UiLanguageChanged;
    private readonly Func<bool> _isTemporaryLocation;
    private readonly UserExceptionService _exceptionService;
    private readonly DetectionPipeline _pipeline;

    // Optional per-use pipeline (explicit opt-in only). When present it is resolved for every add-exception detection and
    // _pipeline is not consulted; an exception from it is handled exactly like any other detection failure below.
    private readonly Func<DetectionPipeline>? _pipelineSource;
    private readonly Func<bool> _isMasterKeyUnavailable;

    // PRIVON 0.4.0 T-1 -- the explicit internal opt-in capability to offer and store the United States choice. Null in a shipped launch: the surface is
    // never told to show the control, and the United States event is not even subscribed, so no request can reach the store.
    private readonly CountryChoiceService? _countryChoices;
    private readonly Func<ISettingsSurface> _surfaceFactory;
    private readonly NativeMessagingHostRegistrationCoordinator _registrationCoordinator;

    // NO_LOCK (this Gate's own CONCURRENCY_CONTRACT instruction, frozen): every public member of
    // this type is reachable ONLY from the single WPF Dispatcher thread in production -- see class
    // doc's own CONCURRENCY paragraph -- so these two fields are read/written without a lock,
    // deliberately, matching the instruction's explicit "do NOT add a new synchronization lock"
    // (correctness comes from serialized dispatcher execution plus ONE_CURRENT_SETTINGS_WINDOW,
    // never a lock this type would otherwise need to invent evidence for).
    private ISettingsSurface? _currentSurface;
    private bool _disposed;

    public SettingsCoordinator(
        ProtectionCategorySettingsService categoryService,
        UserExceptionService exceptionService,
        DetectionPipeline pipeline,
        Func<bool> isMasterKeyUnavailable,
        Func<ISettingsSurface> surfaceFactory,
        NativeMessagingHostRegistrationCoordinator registrationCoordinator,
        Func<DetectionPipeline>? pipelineSource = null,
        CountryChoiceService? countryChoices = null,
        ReplacementLanguageService? replacementLanguage = null,
        UiLanguageService? uiLanguage = null,
        Func<bool>? isTemporaryLocation = null)
    {
        ArgumentNullException.ThrowIfNull(categoryService);
        ArgumentNullException.ThrowIfNull(exceptionService);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(isMasterKeyUnavailable);
        ArgumentNullException.ThrowIfNull(surfaceFactory);
        ArgumentNullException.ThrowIfNull(registrationCoordinator);
        _categoryService = categoryService;
        _exceptionService = exceptionService;
        _pipeline = pipeline;
        _pipelineSource = pipelineSource;
        _isMasterKeyUnavailable = isMasterKeyUnavailable;
        _surfaceFactory = surfaceFactory;
        _registrationCoordinator = registrationCoordinator;
        _countryChoices = countryChoices;
        _replacementLanguage = replacementLanguage;
        _uiLanguage = uiLanguage;
        _isTemporaryLocation = isTemporaryLocation ?? ExecutableLocation.IsCurrentProcessTemporary;
    }

    /// <summary>Raised after a United States choice was stored AND read back as the requested one -- never for a failed or unverified save.</summary>
    internal event EventHandler? CountryChoiceChanged;

    /// <summary>
    /// Raised after a country save attempt that did NOT end as a verified stored choice (including a save that failed part-way). It is a display signal only: the
    /// subscriber must not treat it as "nothing changed" (one of the two records may have been written) and must not start any detection work. It is raised
    /// even when the re-render of the Settings surface itself failed. Success keeps using <see cref="CountryChoiceChanged"/>, unchanged.
    /// </summary>
    internal event EventHandler? CountryChoiceSaveFailed;

    private void RaiseCountryChoiceSaveFailed()
    {
        try { CountryChoiceSaveFailed?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never reach the Settings surface or hide the failure message */ }
    }

    /// <summary>The tray's single Settings entry point. ONE_CURRENT_SETTINGS_WINDOW: activates the
    /// existing surface if one is already open; otherwise constructs a fresh one, wires it, renders
    /// authoritative state (REOPEN_RELOADS), and shows it. Always uses a LIVE Chrome readiness read
    /// (InspectChrome()) -- see <see cref="ShowRequestedForStartup"/> for the one narrow exception.</summary>
    public void ShowRequested() => ShowSurface(chromeReadinessOverride: null);

    // PRIVON 0.3.2 Gate 032-C2R -- EXACTLY_ONE_STARTUP_INSPECTION remediation: PrivonAppUiBridge's
    // Fresh-only startup onboarding branch already obtained a Chrome readiness snapshot from its OWN
    // single InspectChromeReadinessForStartup() call (the exact same InspectChrome() this type's own
    // RenderCurrentState would otherwise call a SECOND time for the surface's initial render). This
    // method shares ShowSurface's identical show/activate/wire logic with ShowRequested() -- never a
    // duplicated Chrome identity/origin/readiness path -- and differs only in feeding that
    // ALREADY-KNOWN snapshot into the FIRST render as an override, exactly the same override
    // mechanism HandleChromeMutation already uses for a Provision/Repair click's own result.
    // CALL_SCOPED_ONLY: the snapshot is never stored -- it flows through exactly one RenderCurrentState
    // call and is then gone; every subsequent render (a mutation result, a reopen, or any other later
    // ShowRequested()) reverts to InspectChrome()'s normal LIVE read, unchanged from before this gate.
    // Only ever meaningful for Fresh (the only state Decision B ever auto-opens Settings for) -- but
    // accepts the readiness value as supplied rather than asserting Fresh itself, since ownership of
    // that classification decision belongs entirely to the caller (PrivonAppUiBridge), not here.
    internal void ShowRequestedForStartup(NativeMessagingRegistrationReadiness chromeReadinessSnapshot) =>
        ShowSurface(chromeReadinessOverride: chromeReadinessSnapshot);

    private void ShowSurface(NativeMessagingRegistrationReadiness? chromeReadinessOverride)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_currentSurface is { } existing)
        {
            existing.Activate();
            return;
        }

        var surface = _surfaceFactory();
        WireSurface(surface);
        _currentSurface = surface;

        RenderCurrentState(surface, chromeReadinessOverride: chromeReadinessOverride);
        surface.Show();
    }

    private void WireSurface(ISettingsSurface surface)
    {
        surface.Closed += (_, _) => OnSurfaceClosed(surface);
        surface.PhoneToggleRequested += (_, desired) => HandleMutation(surface, () => _categoryService.SetPhoneEnabled(desired));
        surface.EmailToggleRequested += (_, desired) => HandleMutation(surface, () => _categoryService.SetEmailEnabled(desired));
        if (_countryChoices is not null)
        {
            surface.UnitedStatesToggleRequested += (_, desired) => HandleCountryToggle(surface, desired);
        }

        if (_countryChoices is { JapanOffered: true })
        {
            surface.JapanToggleRequested += (_, desired) => HandleJapanToggle(surface, desired);
        }

        if (_countryChoices is { UkOffered: true })
        {
            surface.UkToggleRequested += (_, desired) => HandleUkToggle(surface, desired);
        }

        if (_countryChoices is { BrOffered: true })
        {
            surface.BrToggleRequested += (_, desired) => HandleBrToggle(surface, desired);
        }

        if (_countryChoices is { InOffered: true })
        {
            surface.InToggleRequested += (_, desired) => HandleInToggle(surface, desired);
        }

        if (_countryChoices is { CaOffered: true })
        {
            surface.CaToggleRequested += (_, desired) => HandleCaToggle(surface, desired);
        }
        if (_countryChoices is { AuOffered: true })
        {
            surface.AuToggleRequested += (_, desired) => HandleAuToggle(surface, desired);
        }

        surface.ReplacementLanguageChangeRequested += (_, desired) => HandleMutation(surface, () => _replacementLanguage?.Set(desired));
        if (surface is ILanguageSettingsSurface languageSurface)
        {
            languageSurface.UiLanguageChangeRequested += (_, desired) => HandleMutation(surface, () =>
            {
                _uiLanguage?.Set(desired);
                UiLanguageChanged?.Invoke(this, EventArgs.Empty);
            });
        }
        surface.ResetProtectionScopeRequested += (_, _) => HandleMutation(surface, () => _categoryService.Reset());
        surface.ResetExceptionsRequested += (_, _) => HandleMutation(surface, () => _exceptionService.Reset());
        surface.DeleteExceptionRequested += (_, value) =>
            HandleMutation(surface, () => _exceptionService.Delete(value.PiiType, value.CanonicalValue));
        surface.AddExceptionRequested += (_, request) => HandleAddException(surface, request);
        surface.ChromeNativeMessagingProvisionRequested += (_, _) => HandleChromeMutation(surface, ProvisionChrome);
        surface.ChromeNativeMessagingRepairRequested += (_, _) => HandleChromeMutation(surface, RepairChrome);
        surface.EdgeNativeMessagingProvisionRequested += (_, _) => HandleEdgeMutation(surface, ProvisionEdge);
        surface.EdgeNativeMessagingRepairRequested += (_, _) => HandleEdgeMutation(surface, RepairEdge);
    }

    private void OnSurfaceClosed(ISettingsSurface surface)
    {
        if (ReferenceEquals(_currentSurface, surface))
        {
            _currentSurface = null;
        }
    }

    // IMMEDIATE_SAVE / RELOAD_AFTER_WRITE -- see class doc. A mutation failure (including
    // MASTER_KEY_UNAVAILABLE's own thrown InvalidOperationException) is caught here, never
    // rethrown -- the surface must never be left showing a state the underlying attempt did not
    // actually achieve, but this coordinator's own Dispatcher-thread caller (a real WPF event
    // handler) must also never see an unhandled exception escape a UI callback.
    private void HandleMutation(ISettingsSurface surface, Action mutate)
    {
        string? statusMessage = null;
        try
        {
            mutate();
        }
        catch
        {
            statusMessage = GenericFailureMessage;
        }

        RenderCurrentState(surface, statusMessage);
    }

    // PRIVON 0.4.0 T-1 -- the ONE path from a user's United States ON/OFF input to the store. It is reached only from the surface event above, which
    // exists only when the capability was supplied. The save is synchronous on the dispatcher thread, so requests are applied in the order they arrive
    // (a rapid ON, OFF, ON is stored as ON, OFF, ON and ends as the last), a repeated identical request writes nothing, and the surface is ALWAYS
    // re-rendered from what the store reads back, with a message when the save failed. A failure part-way can leave one of the two records changed, so the
    // control shows what could be read back, not necessarily the state before the attempt.
    private void HandleCountryToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetUnitedStates(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        // A failed save is announced exactly once, after the surface was redrawn, and nothing reaches the UI callback: no display may keep a state drawn before the attempt.
        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        // CD-1: the redraw never throws and the success notification is attempted exactly once, even when the stored choice could not be read back for the redraw.
        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    // G5-R2-01 / CD-1 -- the surface update after a country save attempt, failed OR stored; it never throws. Normally this is RenderCurrentState (what the store reads back).
    // If that re-read or render throws, no state drawn before the attempt may stay on screen (not the unsaved checkbox, not an earlier healthy state): both country controls
    // are drawn indeterminate, read-only and unverifiable, with <paramref name="unreadableMessage"/> saying whether the change was NOT saved (failed save) or WAS saved (stored
    // choice) and that the state cannot be confirmed. That second draw repeats no country read, retries no save and calls no pipeline. If even it throws, the Settings surface
    // is closed (it re-reads everything when reopened) rather than left showing stale state.
    private void RenderAfterCountrySave(ISettingsSurface surface, string? statusMessage, string unreadableMessage)
    {
        try
        {
            RenderCurrentState(surface, statusMessage);
        }
        catch
        {
            try
            {
                RenderCurrentState(surface, unreadableMessage, countryChoiceUnreadable: true);
            }
            catch
            {
                try { surface.Close(); }
                catch { /* nothing further can be shown; it must not reach the UI callback */ }
            }
        }
    }

    // The country controls as drawn when the settings could not be read back: effective state off/unverifiable, not editable (SettingsWindow shows them as indeterminate).
    private static readonly UnitedStatesChoiceView UnreadableUnitedStatesView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.UsProductIntegration.UsOptInGate.Unverifiable);
    private static readonly JapanChoiceView UnreadableJapanView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.JpProductIntegration.JpOptInGate.Unverifiable);

    private static readonly UkChoiceView UnreadableUkView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.UkProductIntegration.UkOptInGate.Unverifiable);

    // PRIVON 0.4.2 -- the ONE path from a user's United Kingdom ON/OFF input to the store; the same discipline as HandleJapanToggle (synchronous, ordered, re-rendered
    // from what the store reads back, with a message when the save failed). It never writes another country's entry, but a save over a missing, damaged or stale
    // shared file replaces that file as a whole.
    private void HandleUkToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetUk(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        // Same discipline as HandleJapanToggle: the failure is announced once, after the redraw, and the failure path never throws.
        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    private static readonly BrChoiceView UnreadableBrView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.BrProductIntegration.BrOptInGate.Unverifiable);

    // PRIVON 0.4.3 -- the ONE path from a user's Brazil ON/OFF input to the store; the same discipline as HandleJapanToggle (synchronous, ordered, re-rendered
    // from what the store reads back, with a message when the save failed). It never writes another country's entry, but a save over a missing, damaged or stale
    // shared file replaces that file as a whole.
    private void HandleBrToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetBr(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        // Same discipline as HandleJapanToggle: the failure is announced once, after the redraw, and the failure path never throws.
        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    private static readonly CaChoiceView UnreadableCaView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.CaProductIntegration.CaOptInGate.Unverifiable);

    // PRIVON 0.4.5 -- the ONE path from a user's Canada ON/OFF input to the store; the same discipline as HandleInToggle (synchronous, ordered, re-rendered
    // from what the store reads back, with a message when the save failed). It never writes another country's entry, but a save over a missing, damaged or stale
    // shared file replaces that file as a whole.
    private void HandleCaToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetCa(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    private static readonly AuChoiceView UnreadableAuView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.AuProductIntegration.AuOptInGate.Unverifiable);

    // PRIVON 0.4.6 -- the ONE path from a user's Australia ON/OFF input to the store; the same discipline as HandleInToggle (synchronous, ordered, re-rendered
    // from what the store reads back, with a message when the save failed). It never writes another country's entry, but a save over a missing, damaged or stale
    // shared file replaces that file as a whole.
    private void HandleAuToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetAu(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    private static readonly InChoiceView UnreadableInView = new(
        Enabled: false, Basis: Privon.Storage.CountryChoiceState.Unauthenticated, Editable: false, Gate: Privon.InProductIntegration.InOptInGate.Unverifiable);

    // PRIVON 0.4.4 -- the ONE path from a user's India ON/OFF input to the store; the same discipline as HandleJapanToggle (synchronous, ordered, re-rendered
    // from what the store reads back, with a message when the save failed). It never writes another country's entry, but a save over a missing, damaged or stale
    // shared file replaces that file as a whole.
    private void HandleInToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetIn(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        // Same discipline as HandleJapanToggle: the failure is announced once, after the redraw, and the failure path never throws.
        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    // PRIVON 0.4.1 -- the ONE path from a user's Japan ON/OFF input to the store; the same discipline as HandleCountryToggle (synchronous, ordered,
    // re-rendered from what the store reads back, with a message when the save failed). It never writes the United States entry, but a save over a missing,
    // damaged or stale shared file replaces that file as a whole.
    private void HandleJapanToggle(ISettingsSurface surface, bool desired)
    {
        if (_disposed || _countryChoices is null) return;

        string? statusMessage = null;
        bool stored = false;
        try
        {
            _countryChoices.SetJapan(desired);
            stored = true;
        }
        catch
        {
            statusMessage = CountryChoiceFailureMessage;
        }

        // Same discipline as HandleCountryToggle: the failure is announced once, after the redraw, and the failure path never throws.
        if (!stored)
        {
            RenderAfterCountrySave(surface, statusMessage, CountrySettingsUnreadableMessage);
            RaiseCountryChoiceSaveFailed();
            return;
        }

        RenderAfterCountrySave(surface, statusMessage, CountrySavedUnreadableMessage);
        try { CountryChoiceChanged?.Invoke(this, EventArgs.Empty); }
        catch { /* a subscriber's failure must never undo or hide a stored choice */ }
    }

    // COMMANDER CORRECTION (Gate E5G.1C) -- FAILED_ACTION_MUST_SURFACE: unlike every other mutation
    // above, an explicit Chrome Provision/Repair click cannot use the generic HandleMutation +
    // InspectChrome() re-read pair -- NativeMessagingHostRegistrationCoordinator.Provision/Repair's
    // own return value is FROZEN authority for what THAT attempt actually did (their own class doc:
    // "a non-throwing Install call is never itself treated as success"), and a SEPARATE, independent
    // Inspect() call afterward can legitimately observe a DIFFERENT state (e.g. a failed write that
    // left zero trace re-Inspects as Fresh, not Failed) -- discarding the action's own outcome and
    // substituting that independent observation would silently misrepresent a real failure as
    // "nothing happened" or "still needs repair," never as the failure it was. This method therefore
    // takes the mutation's OWN readiness return value and threads it directly into this one render
    // as an override -- it never calls InspectChrome() a second time for this render. The underlying
    // ownership contract itself is never touched by this: the very next unrelated render (reopen,
    // another toggle) calls RenderCurrentState with no override and InspectChrome() resumes being
    // the sole source of truth, exactly as before.
    private void HandleChromeMutation(ISettingsSurface surface, Func<NativeMessagingRegistrationReadiness> mutate)
    {
        if (_isTemporaryLocation())
        {
            RenderCurrentState(surface, TemporaryLocationMessage);
            return;
        }

        NativeMessagingRegistrationReadiness result;
        try
        {
            result = mutate();
        }
        catch
        {
            result = NativeMessagingRegistrationReadiness.Failed;
        }

        RenderCurrentState(surface, statusMessage: null, chromeReadinessOverride: result);
    }

    // PRIVON 0.3.1 Gate E5G.1G -- the exact Edge counterpart of HandleChromeMutation, same reasoning:
    // Provision()/Repair()'s own return value is the authority for what THAT click did, threaded
    // directly into this one render as an override rather than discarded in favor of a second,
    // independent InspectEdge() read.
    private void HandleEdgeMutation(ISettingsSurface surface, Func<NativeMessagingRegistrationReadiness> mutate)
    {
        if (_isTemporaryLocation())
        {
            RenderCurrentState(surface, TemporaryLocationMessage);
            return;
        }

        NativeMessagingRegistrationReadiness result;
        try
        {
            result = mutate();
        }
        catch
        {
            result = NativeMessagingRegistrationReadiness.Failed;
        }

        RenderCurrentState(surface, statusMessage: null, edgeReadinessOverride: result);
    }

    // CANONICALIZATION -- see class doc. Every rejection path below reloads authoritative state
    // alongside its own distinct, generic, non-content-bearing status message -- request.RawValue
    // itself is never placed into any message.
    private void HandleAddException(ISettingsSurface surface, AddExceptionRequest request)
    {
        DetectionResult detectionResult;
        try
        {
            detectionResult = (_pipelineSource is null ? _pipeline : _pipelineSource()).Detect(request.RawValue);
        }
        catch
        {
            RenderCurrentState(surface, GenericFailureMessage);
            return;
        }

        if (detectionResult.Candidates.Count == 0)
        {
            RenderCurrentState(surface, NoCandidateMessage);
            return;
        }

        if (detectionResult.Candidates.Count > 1)
        {
            RenderCurrentState(surface, MultipleCandidateMessage);
            return;
        }

        var candidate = detectionResult.Candidates[0];
        if (candidate.PiiType != request.SelectedType)
        {
            RenderCurrentState(surface, TypeMismatchMessage);
            return;
        }

        // D3B0-A A.9 §7.2 site 4 -- explicit PRESENT check before Add, which takes a
        // non-nullable CanonicalValue. An ABSENT canonical is never persisted as an exception.
        if (candidate.Canonical is not { } canonicalToAdd) return;
        HandleMutation(surface, () => _exceptionService.Add(candidate.PiiType, canonicalToAdd));
    }

    // PRIVON v0.2.1 Gate 3C DEGRADED_STORAGE_STATUS_CORRECTION: StatusMessage carries ONLY the
    // transient action/mutation-feedback fact -- it NEVER absorbs or synthesizes the degraded-
    // storage banner text as a fallback (an earlier version of this method did exactly that via
    // `statusMessage ?? (unavailable ? MasterKeyUnavailableBanner : null)`, which is precisely what
    // let a subsequent mutation-failure StatusMessage silently erase the degraded-storage
    // explanation -- see this Gate's own audit-correction instruction). MasterKeyUnavailable
    // remains the SOLE authoritative degraded-storage signal; a real ISettingsSurface renders both
    // facts as independent, simultaneously-visible presentation concerns -- see SettingsWindow's
    // own RenderState.
    // PRIVON 0.3.1 Gate E5G.1C, corrected (Gate E5G.1G extends the identical reasoning to Edge):
    // <paramref name="chromeReadinessOverride"/>/<paramref name="edgeReadinessOverride"/> exist ONLY
    // for HandleChromeMutation/HandleEdgeMutation's own use -- every other caller (ShowRequested,
    // every non-browser HandleMutation/HandleAddException path) omits both, so each browser's
    // readiness continues to come from the browser-specific Inspect method. Those methods first
    // enforce ReleaseBrowserSupportPolicy; only a browser supported by this release reaches the
    // registration coordinator's read-only Inspect call.
    private void RenderCurrentState(
        ISettingsSurface surface,
        string? statusMessage = null,
        NativeMessagingRegistrationReadiness? chromeReadinessOverride = null,
        NativeMessagingRegistrationReadiness? edgeReadinessOverride = null,
        bool countryChoiceUnreadable = false)
    {
        var categories = _categoryService.Load();
        var exceptions = _exceptionService.List();
        var unavailable = _isMasterKeyUnavailable();

        surface.RenderState(new SettingsViewState(
            PhoneEnabled: categories.PhoneEnabled,
            EmailEnabled: categories.EmailEnabled,
            Exceptions: exceptions,
            MasterKeyUnavailable: unavailable,
            StatusMessage: statusMessage,
            ChromeNativeMessagingReadiness: chromeReadinessOverride ?? InspectChrome(),
            EdgeNativeMessagingReadiness: edgeReadinessOverride ?? InspectEdge(),
            // countryChoiceUnreadable is used only by RenderAfterCountrySave: no country store read is made then.
            UnitedStatesChoice: countryChoiceUnreadable ? UnreadableUnitedStatesView : _countryChoices?.ViewUnitedStates(unavailable),
            JapanChoice: countryChoiceUnreadable ? (_countryChoices?.JapanOffered == true ? UnreadableJapanView : null) : _countryChoices?.ViewJapan(unavailable),
            UkChoice: countryChoiceUnreadable ? (_countryChoices?.UkOffered == true ? UnreadableUkView : null) : _countryChoices?.ViewUk(unavailable),
            BrChoice: countryChoiceUnreadable ? (_countryChoices?.BrOffered == true ? UnreadableBrView : null) : _countryChoices?.ViewBr(unavailable),
            InChoice: countryChoiceUnreadable ? (_countryChoices?.InOffered == true ? UnreadableInView : null) : _countryChoices?.ViewIn(unavailable),
            CaChoice: countryChoiceUnreadable ? (_countryChoices?.CaOffered == true ? UnreadableCaView : null) : _countryChoices?.ViewCa(unavailable),
            AuChoice: countryChoiceUnreadable ? (_countryChoices?.AuOffered == true ? UnreadableAuView : null) : _countryChoices?.ViewAu(unavailable),
            ReplacementLanguage: _replacementLanguage?.Load(),
            UiLanguage: _uiLanguage?.Load()));
    }

    // PRIVON 0.3.1 Gate E5G.1C -- CHROME_PROVISIONING: the verified Chrome identity is resolved
    // exclusively through VerifiedBrowserExtensionIdentities (never invented/guessed here), and every
    // readiness/mutation call is routed through the single ALREADY-OWNED
    // NativeMessagingHostRegistrationCoordinator this type was constructed with -- never a second,
    // independently-constructed registrar/environment/coordinator instance. InspectChrome is
    // read-only (called on every render, including on open) and safe to run unconditionally;
    // ProvisionChrome/RepairChrome are reachable ONLY from their own explicit WireSurface
    // subscriptions above, never from RenderCurrentState/ShowRequested itself.
    private NativeMessagingRegistrationReadiness InspectChrome()
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Chrome))
            return NativeMessagingRegistrationReadiness.Failed;
        if (!VerifiedBrowserExtensionIdentities.TryGet(NativeMessagingBrowser.Chrome, out var identity))
            return NativeMessagingRegistrationReadiness.Failed;

        return _registrationCoordinator.Inspect(identity.Browser, identity.NativeMessagingOrigin);
    }

    // Returns the coordinator's OWN Provision() outcome -- see HandleChromeMutation's own doc for
    // why that exact value, not a subsequent independent Inspect(), is what gets displayed.
    private NativeMessagingRegistrationReadiness ProvisionChrome()
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Chrome))
            return NativeMessagingRegistrationReadiness.Failed;
        if (!VerifiedBrowserExtensionIdentities.TryGet(NativeMessagingBrowser.Chrome, out var identity))
            return NativeMessagingRegistrationReadiness.Failed;

        return _registrationCoordinator.Provision(identity.Browser, identity.NativeMessagingOrigin);
    }

    // PRIVON 0.3.2 Gate 032-C2 -- STARTUP_READONLY_INSPECTION: PrivonAppUiBridge's own new one-time
    // startup onboarding check reuses this SAME InspectChrome() classification verbatim -- never a
    // second, independently-derived Chrome identity/policy path -- so Settings' own rendering and
    // the startup check can never independently drift. Read-only: identical zero-mutation guarantee
    // as InspectChrome() itself; carries no ownership/policy judgment of its own.
    internal NativeMessagingRegistrationReadiness InspectChromeReadinessForStartup() => InspectChrome();

    // Returns the coordinator's OWN Repair() outcome -- same reasoning as ProvisionChrome.
    private NativeMessagingRegistrationReadiness RepairChrome()
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Chrome))
            return NativeMessagingRegistrationReadiness.Failed;
        if (!VerifiedBrowserExtensionIdentities.TryGet(NativeMessagingBrowser.Chrome, out var identity))
            return NativeMessagingRegistrationReadiness.Failed;

        return _registrationCoordinator.Repair(identity.Browser, identity.NativeMessagingOrigin);
    }

    // PRIVON 0.3.1 Chrome-only remediation: Edge's identity and registration implementation remain
    // intact below for future reactivation, but the shared release policy fails closed before any
    // read or mutation reaches that implementation in 0.3.1. Chrome and Edge remain mechanically
    // independent -- each reachable coordinator call supplies only its own browser axis.
    private NativeMessagingRegistrationReadiness InspectEdge()
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Edge))
            return NativeMessagingRegistrationReadiness.Failed;
        if (!VerifiedBrowserExtensionIdentities.TryGet(NativeMessagingBrowser.Edge, out var identity))
            return NativeMessagingRegistrationReadiness.Failed;

        return _registrationCoordinator.Inspect(identity.Browser, identity.NativeMessagingOrigin);
    }

    private NativeMessagingRegistrationReadiness ProvisionEdge()
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Edge))
            return NativeMessagingRegistrationReadiness.Failed;
        if (!VerifiedBrowserExtensionIdentities.TryGet(NativeMessagingBrowser.Edge, out var identity))
            return NativeMessagingRegistrationReadiness.Failed;

        return _registrationCoordinator.Provision(identity.Browser, identity.NativeMessagingOrigin);
    }

    private NativeMessagingRegistrationReadiness RepairEdge()
    {
        if (!ReleaseBrowserSupportPolicy.IsSupported(NativeMessagingBrowser.Edge))
            return NativeMessagingRegistrationReadiness.Failed;
        if (!VerifiedBrowserExtensionIdentities.TryGet(NativeMessagingBrowser.Edge, out var identity))
            return NativeMessagingRegistrationReadiness.Failed;

        return _registrationCoordinator.Repair(identity.Browser, identity.NativeMessagingOrigin);
    }

    /// <summary>Idempotent. Closes whatever surface is currently tracked, if any -- ensures no
    /// Settings window remains open once application shutdown proceeds
    /// (SETTINGS_CLOSED_BEFORE_UI_BRIDGE_TEARDOWN -- see <see cref="PrivonAppUiBridge.Dispose"/>).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        var surface = _currentSurface;
        _currentSurface = null;
        surface?.Close();
    }
}
