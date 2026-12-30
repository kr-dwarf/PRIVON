using Privon.Connect;
using System.IO;
using Privon.Detection.Restoration;
using System.Runtime.ExceptionServices;
using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.AuProductIntegration;
using Privon.InProductIntegration;
using Privon.Browser;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.UkProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App;

/// <summary>
/// Phase 3C STEP36 -- the App live composition root, extended in Phase 3C STEP38 with the Windows
/// session-lock sensitive-state-discard capability and in Phase 0.2E with the second, independent
/// <see cref="ForegroundChangeMonitor"/> trigger (Phase 0.2A-D's HYBRID clipboard-protection
/// architecture). Owns the ONE process-wide instance of every shared-identity leaf component
/// (<see cref="ClipboardOperationGate"/>/<see cref="ClipboardDecisionScopeLifecycle"/>/
/// <see cref="ClipboardComposerVerifier"/>/<see cref="ClipboardChangeMonitor"/>/
/// <see cref="ComposerTextReader"/>/<see cref="ISessionLockNotification"/>/
/// <see cref="ForegroundChangeMonitor"/>), wires the real production object graph exactly once, and
/// starts/stops it in the frozen order (Phase 3C STEP35/STEP35.1, extended STEP38, STEP61/Phase
/// 0.2E). This is a plain CLR class -- no DI container/framework, no WPF <c>Application</c>/
/// <c>Window</c>/<c>Dispatcher</c> dependency of any kind -- so it can be constructed and exercised
/// deterministically from <c>Privon.App.Tests</c> without ever instantiating
/// <see cref="System.Windows.Application"/>. <c>App.xaml.cs</c> is a thin adapter that owns exactly
/// one instance of this type.
///
/// STORAGE_ROOT (frozen, APP_COMPOSITION_ROOT_STORAGE_PATH): the production storage root is exactly
/// <see cref="ProductionStorageRootPath"/> -- <c>%LocalAppData%\PRIVON</c>. No fallback to
/// <c>Path.GetTempPath()</c>/<c>Directory.GetCurrentDirectory()</c>/<c>Environment.CurrentDirectory</c>/
/// any repo-relative path exists anywhere in this type. <see cref="PrivonLocalStore.OpenOrCreate"/>
/// remains solely responsible for creating that directory -- this type never calls
/// <c>Directory.CreateDirectory</c> itself and never logs the absolute path.
///
/// OBJECT_GRAPH / SHARED_IDENTITY (frozen, extended Phase 0.2E): exactly one
/// <see cref="ClipboardOperationGate"/>, one <see cref="ClipboardDecisionScopeLifecycle"/> (backing
/// all three of <see cref="IClipboardNotificationLifecycle"/>/<see cref="IClipboardDecisionScopeLifecycle"/>/
/// <see cref="IClipboardGenerationSnapshot"/>), one <see cref="ClipboardComposerVerifier"/> (backing
/// both <see cref="IClipboardComposerVerificationHandoff"/> and
/// <see cref="IClipboardComposerVerificationInvalidation"/> for the coordinator AND the resolver's
/// own handoff), one <see cref="ClipboardChangeMonitor"/> (backing both the read and write
/// transports), one <see cref="ComposerTextReader"/>, one <see cref="ISessionLockNotification"/>, and
/// one <see cref="ForegroundChangeMonitor"/> (backing the coordinator's own
/// <see cref="IClipboardForegroundTrigger"/> dependency, via <see cref="ClipboardForegroundTrigger"/>)
/// exist per instance of this type. The one <see cref="ClipboardPrivacyProcessor"/> and one
/// <see cref="ForegroundTargetCapture"/> constructed in <see cref="Start"/> are likewise reused by
/// both <see cref="ClipboardPrivacyCoordinator"/> and <see cref="ClipboardDecisionActionResolver"/>
/// -- never a second, independent instance of either. The session-lock notification has exactly ONE
/// consumer -- this type's own <see cref="OnSessionLocked"/> callback -- so no other component ever
/// references it. The <see cref="ForegroundChangeMonitor"/> has exactly ONE consumer -- the
/// coordinator's own <see cref="IClipboardForegroundTrigger"/> dependency, via the
/// <see cref="ClipboardForegroundTrigger"/> adapter constructed once in <see cref="BuildGraph"/> --
/// <see cref="ClipboardDecisionActionResolver"/> never receives it, exactly like the resolver never
/// receives <see cref="IClipboardReadTransport.Changed"/>/<see cref="IClipboardNotificationLifecycle"/>
/// directly either (the resolver's own entry point is always an explicit
/// <c>ResolveAsync</c> call, never trigger-driven).
///
/// DIRECT_OWNERSHIP (frozen minimal set, extended STEP38, extended Phase 0.2E): only the components
/// that need lifecycle/disposal/entrypoint ownership are held as fields --
/// <see cref="ISessionLockNotification"/>/<see cref="ClipboardChangeMonitor"/>/
/// <see cref="ComposerTextReader"/>/<see cref="ForegroundChangeMonitor"/>/
/// <see cref="ClipboardOperationGate"/>/<see cref="ClipboardDecisionScopeLifecycle"/>/
/// <see cref="ClipboardComposerVerifier"/>/<see cref="ClipboardPrivacyCoordinator"/>/
/// <see cref="ClipboardDecisionActionResolver"/>. Transitive dependencies already kept alive by their
/// live consumers (the read/write/composer-read/foreground-trigger transports, the trust/exception
/// provider, the privacy processor, the decision-session publisher, the foreground target capture)
/// are deliberately NOT duplicated as separate fields here -- GC reachability through the
/// coordinator/resolver/verifier is sufficient, and a duplicate field would only be dead weight.
/// <see cref="ForegroundChangeMonitor"/> is held directly, exactly mirroring <see cref="ClipboardChangeMonitor"/>'s
/// own reason for being a direct-ownership field despite the COORDINATOR (not this type) being what
/// actually calls its <c>Start</c>/<c>Stop</c> (via the <see cref="ClipboardForegroundTrigger"/>
/// seam) -- this type still needs the raw instance for disposal ownership and for
/// STARTUP_FAILURE_ROLLBACK to reach it even when the coordinator never got far enough to touch it
/// at all.
///
/// START_ORDER (frozen, Phase 3C STEP35.1, revised STEP38, revised Phase 0.2E): the ENTIRE object
/// graph is fully constructed (including subscribing <see cref="OnSessionLocked"/> to
/// <see cref="ISessionLockNotification.Locked"/> -- see <see cref="BuildGraph"/>) before any callback
/// source becomes live, then <see cref="ISessionLockNotification.Start"/>, then
/// <see cref="ComposerTextReader.Start"/>, then <see cref="ClipboardPrivacyCoordinator.Start"/> LAST
/// -- that single coordinator call is what ultimately starts BOTH <see cref="ClipboardChangeMonitor"/>
/// (via its own internal <see cref="IClipboardReadTransport.Start"/> call) AND
/// <see cref="ForegroundChangeMonitor"/> (via its own internal, optional
/// <see cref="IClipboardForegroundTrigger.Start"/> call, per <see cref="ClipboardPrivacyCoordinator.Start"/>'s
/// own frozen STARTUP_ORDER: clipboard transport started before the foreground trigger); this type
/// never calls <see cref="ClipboardChangeMonitor.Start"/> or <see cref="ForegroundChangeMonitor.Start"/>
/// directly, and never calls <see cref="Privon.Windows.SessionLockMonitor.Start"/> directly either
/// (only ever through <see cref="ISessionLockNotification"/>). The session-lock observer becomes live
/// BEFORE clipboard protection does, so a lock event can never be missed once protection begins
/// (Phase 3C STEP38 instruction's explicit ordering preference) -- but its own callback targets
/// (<c>_lifecycle</c>/<c>_verifier</c>) are already fully constructed by the time it starts, so no
/// callback can ever reach a partially-built graph either.
///
/// STARTUP_FAILURE_ROLLBACK (frozen, revised STEP38, revised Phase 0.2E): a single <c>try</c>/<c>catch</c>
/// wraps graph construction, the session-lock-observer start, the composer-reader start, and the
/// coordinator start (which itself starts both the clipboard monitor and the foreground monitor)
/// together -- ANY exception at ANY of those stages triggers the identical
/// <see cref="RollbackPartialStartup"/> cleanup (each step individually swallowed so a cleanup
/// failure never masks the original startup exception) before the original exception is rethrown
/// unchanged. Whatever direct-ownership fields never got assigned before the failure simply stay
/// <see langword="null"/> and are skipped by that cleanup -- there is no "degraded success" state; a
/// failed <see cref="Start"/> always leaves this instance with no active protection pipeline. Session-
/// lock detection is now REQUIRED security infrastructure (Phase 3C STEP38 instruction, frozen) --
/// its own <see cref="ISessionLockNotification.Start"/> failure fails the whole composition-root
/// startup exactly like a <see cref="ComposerTextReader.Start"/>/<see cref="ClipboardPrivacyCoordinator.Start"/>
/// failure already does; there is no "run without lock protection" fallback path anywhere in this
/// type. If <see cref="ForegroundChangeMonitor.Start"/> itself fails INSIDE the coordinator's own
/// <c>Start</c> call (e.g. it was already started via some other path before this composition ever
/// ran), the coordinator's own STARTUP_FAILURE_ROLLBACK already stops whatever it itself started
/// (the clipboard transport) before rethrowing -- this type's own <see cref="RollbackPartialStartup"/>
/// then independently disposes the raw <see cref="ForegroundChangeMonitor"/> field it directly owns,
/// exactly mirroring how it already disposes <c>_monitor</c> regardless of which layer actually
/// called <c>Start</c> on it.
///
/// SHUTDOWN_ORDER (frozen, Phase 3C STEP36 instruction, revised STEP38, revised Phase 0.2E): the
/// session-lock observer is unsubscribed and stopped FIRST -- <see cref="ISessionLockNotification.Locked"/>
/// -= <see cref="OnSessionLocked"/> then <see cref="ISessionLockNotification.Stop"/> -- so no lock
/// callback can ever fire into a dependency this type is about to tear down, THEN
/// <see cref="ClipboardPrivacyCoordinator.Dispose"/> (which itself stops both the clipboard transport
/// and, if it owns it, the foreground trigger -- see that type's own PerformCleanup doc) -&gt;
/// <see cref="ClipboardComposerVerifier.InvalidatePending"/> -&gt;
/// <see cref="ClipboardDecisionScopeLifecycle.Reset"/> -&gt; <see cref="ComposerTextReader.Dispose"/>
/// -&gt; <see cref="ClipboardChangeMonitor.Dispose"/> -&gt; <see cref="ForegroundChangeMonitor.Dispose"/>
/// -&gt; <see cref="ClipboardOperationGate.Dispose"/>. <see cref="ForegroundChangeMonitor.Dispose"/>
/// is placed immediately after <see cref="ClipboardChangeMonitor.Dispose"/> -- mirroring the
/// coordinator's own CLEANUP_ORDER, which always stops the clipboard transport before the foreground
/// trigger -- and is itself always safe to call even though the coordinator's own
/// <see cref="ClipboardPrivacyCoordinator.Dispose"/> (above) has typically already called
/// <see cref="ForegroundChangeMonitor.Stop"/> on it via the trigger seam: <c>Stop</c> is
/// idempotent-on-already-stopped (see that type's own doc), so this second, direct call is always a
/// safe no-op by the time it runs, exactly like the identical existing
/// <see cref="ClipboardChangeMonitor.Dispose"/>-after-coordinator-already-stopped-it sequence this
/// type has always relied on. <see cref="Dispose"/> runs every step even if an earlier one fails
/// (each wrapped independently), so the sensitive-state-discard steps always run regardless of an
/// observer/coordinator/reader/monitor cleanup failure -- but this instance is only marked fully
/// disposed once every step succeeded (mirroring this codebase's established
/// DISPOSE_FAILURE_BEHAVIOR discipline: a later retry genuinely retries cleanup rather than silently
/// no-op'ing over an unresolved failure); the FIRST failure encountered is what ultimately
/// propagates. <see cref="ISessionLockNotification"/> declares no <c>Dispose</c> member of its own --
/// <see cref="ISessionLockNotification.Stop"/> alone already achieves full, deterministic teardown
/// (unregister/destroy/join), exactly like calling <see cref="Privon.Windows.SessionLockMonitor.Stop"/>
/// directly would.
///
/// SESSION_LOCK_CALLBACK (Phase 3C STEP37/STEP37.1, frozen, implemented in <see cref="OnSessionLocked"/>):
/// runs synchronously on the underlying owner thread, does EXACTLY <c>lifecycle.Reset()</c> then
/// <c>verifier.InvalidatePending()</c> -- in that exact order (Reset is the generation-axis
/// invalidation linearization point; InvalidatePending is the pending-reference lifetime cleanup
/// boundary) -- and returns. Never acquires <see cref="ClipboardOperationGate"/>, never performs UI
/// Automation, never touches clipboard content, never mutates Storage, never logs anything (both
/// calls are already bounded, lock-only operations -- Phase 3B STEP16.1's CALLBACK_LOCK_ACCEPTABILITY
/// finding, applied identically here). On unlock (or any other WTS reason code), no App code runs at
/// all -- <see cref="Privon.Windows.SessionLockMonitor"/> itself never raises a notification for
/// anything except <c>WTS_SESSION_LOCK</c> (see that type's own 0.1_SCOPE doc); this type does not
/// restore scope/grants/pending state on unlock and never will.
///
/// OUT OF SCOPE for this STEP (deliberately not implemented anywhere near this type): a
/// <c>ProtectionState</c> aggregator, any automatic/timer/callback-triggered
/// <see cref="ClipboardComposerVerifier.VerifyAsync"/> call (remains explicit-user-triggered future
/// behavior), Send-intent interception, BypassOnce, a <c>MainWindow</c>/<c>StartupUri</c>, hotkeys,
/// and WTS session-disconnect/logoff hardening (<c>SESSION_DISCONNECT_HARDENING</c> remains
/// OPEN/optional/deferred). NeedsDecision UI and the tray icon are NOT out of scope of the product
/// as a whole -- both are live, owned by <see cref="PrivonAppUiBridge"/>, which is constructed
/// directly on top of this type's own exposed <see cref="Resolver"/>/<see cref="Lifecycle"/>/
/// <see cref="SessionPublisher"/> (see <see cref="PrivonAppUiBridge.CreateProduction"/>) -- they are
/// simply out of scope of THIS type's own direct ownership, exactly like every other field this
/// type exposes rather than owns.
/// </summary>
internal sealed class PrivonAppComposition : IDisposable
{
    /// <summary>
    /// APP_COMPOSITION_ROOT_STORAGE_PATH (frozen): the ONLY production storage root --
    /// <c>%LocalAppData%\PRIVON</c>. Computed once, at type load; never a temp directory, never the
    /// current working directory, never a repo-relative path.
    /// </summary>
    internal static readonly string ProductionStorageRootPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PRIVON");

    private readonly string _storageRootPath;
    private readonly object _gate = new();

    private bool _startCalled;
    private bool _disposed;

    // Direct-ownership roots -- see this type's own DIRECT_OWNERSHIP doc above.
    // _sessionLockNotification/_monitor/_composerReader/_foregroundChangeMonitor are assigned in the
    // constructor (construction alone starts no thread and performs no I/O); every other
    // direct-ownership field is assigned only once graph construction inside Start() reaches it, so a
    // startup failure never leaves a field pointing at something this type never actually built.
    private readonly ISessionLockNotification _sessionLockNotification;
    private readonly ClipboardChangeMonitor _monitor;
    private readonly ComposerTextReader _composerReader;
    private readonly ForegroundChangeMonitor _foregroundChangeMonitor;
    private ClipboardOperationGate? _operationGate;
    private ClipboardDecisionScopeLifecycle? _lifecycle;
    private ClipboardComposerVerifier? _verifier;
    private ClipboardPrivacyCoordinator? _coordinator;
    private ClipboardDecisionActionResolver? _resolver;
    private ClipboardDecisionSessionPublisher? _sessionPublisher;

    // PRIVON 0.3.0 Gate 1C.1 -- held so this composition's own shutdown can reach it (Blocker 3:
    // retained-handle lifecycle propagation). Previously a Start()-local variable never disposed by
    // anything -- the real Win32ForegroundTargetSource it constructs by default now retains a
    // process handle and an executable file handle (Gate 1B), so disposal must be wired here exactly
    // like _composerReader/_monitor already are.
    private ForegroundTargetCapture? _targetCapture;

    // PRIVON 0.3.1 Gate 031F4.3 -- the App-lifetime foreground epoch counter. Held so this
    // composition can (a) call EstablishInitialEpoch only AFTER the native foreground hook is
    // provably installed, and (b) dispose it -- unsubscribing its Changed handler -- in both the
    // partial-startup rollback and the normal shutdown path, exactly like _targetCapture already is.
    // Constructed in BuildGraph BEFORE the coordinator, which is what makes this tracker's own
    // subscription strictly precede the coordinator's (TRACKER_SUBSCRIBES_FIRST, Gate 031F4.1).
    private ForegroundEpochTracker? _epochTracker;

    // PRIVON 0.3.1 Gate 031F6I.1 (E3) -- the Web channel host server's own isolated runtime. Started
    // ONLY after Windows protection has already fully and successfully started (see Start(), below
    // the existing try/catch), and constructed via a fully self-contained factory that never throws --
    // a Web server startup failure must never prevent, or roll back, Windows clipboard protection
    // (Gate 031F6I.1 B2). Disposed FIRST in Dispose(), independently contained, for the identical
    // reason in reverse: a Web teardown failure must never block the Windows teardown steps below it.
    private WebServerRuntime? _webServer;

    // PRIVON 0.3.1 Gate E5F (SHARED_CHANNEL_TRUTH) -- constructed early, in BuildGraph, alongside the
    // other shared roots -- BEFORE the Windows-side coordinator/resolver, and long before Start()
    // reaches the Web server startup line below the try/catch. Construction alone has no observable
    // side effect (no thread, no I/O, no listener) so building these here does not violate the frozen
    // "Web server starts only after Windows protection has fully succeeded" ordering (Gate 031F6I.1
    // B2) -- only WebServerRuntime.StartOrNull's OWN accept loop/pipe listener still start there. The
    // SAME two instances are later handed to WebServerRuntime.StartOrNull, so the composed
    // WebClipboardAuthorizationSource below and the real Web channel host server always consult
    // identical channel truth -- never two independent registries that could disagree.
    private WebChannelRegistry? _webRegistry;
    private WebChannelManager? _webManager;

    // PRIVON 0.3.1 Gate E5F -- the one production WebClipboardAuthorizationSource this composition
    // ever constructs, built in BuildGraph against _webRegistry/_webManager (above) and the already-
    // existing _targetCapture/_epochTracker fields, and threaded into both
    // ClipboardPrivacyCoordinator's and ClipboardDecisionActionResolver's existing optional
    // webAuthorizationSource constructor parameter -- never a second, independently-constructed
    // instance. Production stays fail-closed: WebExtensionOriginAllowlist.Production is the single
    // authority for the exact verified extension origins that may reach this source's decision-time
    // bracket. Exposed via
    // WebAuthorizationSource below; not IDisposable (see that type's own doc) so it needs no explicit
    // teardown step in RollbackPartialStartup/Dispose beyond simply nulling the field.
    private WebClipboardAuthorizationSource? _webAuthorizationSource;

    // PRIVON v0.2.1 Gate 3C -- the Settings UI's own backend seams. _store is retained (unlike the
    // read-only *Provider locals BuildGraph already constructs) purely so IsMasterKeyUnavailable
    // below can expose Storage's own metadata-only signal -- never a second, independently-drifting
    // source of truth (see PrivonLocalStore.IsMasterKeyUnavailable's own doc). Assigned once, in
    // BuildGraph, exactly like every other direct-ownership field here.
    private PrivonLocalStore? _store;
    private ProtectionCategorySettingsService? _categorySettingsService;
    private ReplacementLanguageService? _replacementLanguageService;
    private UiLanguageService? _uiLanguageService;
    private SessionVault? _sessionVault;
    private PasteLedger? _pasteLedger;
    private ConnectionService? _connections;
    private HookPipeServer? _hookServer;
    private RestorationController? _restoration;
    private ProtectionPause? _protectionPause;
    private System.Threading.Timer? _idleTimer;
    private LifetimeSettingsService? _lifetimeSettings;
    private ResidualReminder? _reminder;
    private ClipboardCleanupAction? _cleanup;
    private CopyRecordStore? _copyRecords;

    // PRIVON 0.4.0 T-1 -- EXPLICIT OPT-IN (false unless a gated owner or the experimental host asks for it): offer the United States ON/OFF choice in Settings. Only when set does
    // BuildGraph create the service that stores it (over the SAME store instance as the other services); otherwise Settings shows no country control.
    private readonly bool _offerUnitedStatesChoice;
    private CountryChoiceService? _countryChoiceService;
    private UserExceptionService? _userExceptionService;

    // Phase 3C STEP41.1 correction (STEP43.1): the ONE diagnostic recorder instance for the whole
    // process -- but as of this STEP, only ever constructed at all when _enableDiagnostics is true
    // (see BuildGraph). PUBLIC_DIAGNOSTIC_DEFAULT_OFF (frozen, STEP43.1): the public, parameterless
    // production constructor below resolves _enableDiagnostics from a single environment-variable
    // check (DiagnosticsEnabledFromEnvironment) -- normal public launches never set that variable,
    // so this field simply stays null for the lifetime of the whole process: no FileStream is ever
    // opened, no background writer Task is ever started (FileClipboardDiagnosticRecorder's own
    // constructor does both unconditionally the instant it is constructed -- so "don't open the
    // file" alone is not enough; the fix is "never construct the type at all" in the default path).
    // Still holds no sensitive/security state of any kind when it IS constructed, so its disposal
    // remains placed last, after every other direct-ownership field, in both
    // RollbackPartialStartup and Dispose -- it never participates in, and never affects the
    // relative order of, any of this type's already-frozen sensitive-state-discard steps.
    private FileClipboardDiagnosticRecorder? _diagnostics;

    // EXPLICIT_QA_DIAGNOSTICS_GATE (frozen, STEP43.1): the sole switch controlling whether
    // BuildGraph constructs a real FileClipboardDiagnosticRecorder at all. Set once, in the
    // constructor, from either the caller-supplied test seam (internal constructor) or the
    // environment-variable check (public constructor) -- never re-evaluated afterward, never a
    // settings screen, never persisted anywhere.
    private readonly bool _enableDiagnostics;

    // EXPLICIT OPT-IN (null for a composition without U.S. detection; the shipped launch sets it from its gated owner). When set, it supplies the detection pipeline for EVERY consumer this
    // composition wires -- the clipboard processor built in BuildGraph and the Settings add-exception canonicalizer
    // PrivonAppUiBridge.CreateProduction wires -- as one shared per-use delegate, so both always see the same current
    // pipeline. It is resolved at the start of each use; a failure of the delegate fails that use and is never replaced by
    // an earlier pipeline. The shipped constructor never sets it, so the default pipeline is built exactly as before.
    private readonly Func<DetectionPipeline>? _detectionPipelineSource;

    // PROTECTION STATUS (every launch, shipped included): the aggregator that turns each attempt's terminal event into a ProtectionState, so a
    // failed rewrite, a processing exception or a pending decision is a recorded state the tray can show rather than silence. Built in BuildGraph
    // for every composition; it does not depend on which detection pipeline is in use, so it changes no detection scope. It decorates the optional
    // diagnostic recorder; it performs no I/O, holds no clipboard text, and blocks nothing.
    private ClipboardProtectionStatusTracker? _protectionStatus;

    // EXPLICIT OPT-IN ONLY (null for a composition without U.S. detection): what the opt-in U.S. pipeline states about its detectors right now. When null the
    // tray shows no U.S. readiness at all -- nothing is inferred from the pipeline source. It is read on the UI thread at render time and never cached.
    private readonly Func<UsReadinessReport>? _usReadinessSource;

    // SHIPPED OPT-IN (P1; null for a composition without U.S. detection): serves the shipped pipeline until the user has explicitly activated U.S. detection,
    // owns the readiness the tray shows, and tells Settings whether the production authority is usable. Disposed last, with the composition.
    private readonly UsGatedOptInOwner? _usGatedOwner;

    // SHIPPED JAPAN OPT-IN (0.4.1; null when the composition has no Japan pack): layered over the U.S. owner above, it serves exactly what that owner
    // serves until the user has explicitly activated Japan detection. Independent of the U.S. choice. Disposed with the composition.
    private readonly JpGatedOptInOwner? _jpGatedOwner;

    // SHIPPED UNITED KINGDOM OPT-IN (0.4.2; null when the composition has no UK pack): layered over the Japan owner above (which is layered over the U.S. owner), it
    // serves exactly what that owner serves until the user has explicitly activated UK detection. Independent of the U.S. and Japan choices. Disposed with the composition.
    private readonly UkGatedOptInOwner? _ukGatedOwner;

    // SHIPPED BRAZIL OPT-IN (0.4.3; null when the composition has no Brazil pack): layered over the United Kingdom owner above, it serves exactly what that owner
    // serves until the user has explicitly activated Brazil detection. Independent of the other choices. Disposed with the composition.
    private readonly BrGatedOptInOwner? _brGatedOwner;

    // SHIPPED INDIA OPT-IN (0.4.4; null when the composition has no India pack): layered over the Brazil owner above, it serves exactly what that owner
    // serves until the user has explicitly activated India detection. Independent of the other choices. Disposed with the composition.
    private readonly InGatedOptInOwner? _inGatedOwner;

    // SHIPPED CANADA OPT-IN (0.4.5; null when the composition has no Canada pack): layered over the Canada owner above, it serves exactly what that owner
    // serves until the user has explicitly activated Canada detection. Independent of the other choices. Disposed with the composition.
    private readonly CaGatedOptInOwner? _caGatedOwner;

    // SHIPPED AUSTRALIA OPT-IN (0.4.6; null when the composition has no Australia pack): layered over the Canada owner above, it serves exactly what that owner
    // serves until the user has explicitly activated Australia detection. Independent of the other choices. Disposed with the composition.
    private readonly AuGatedOptInOwner? _auGatedOwner;

    /// <summary>
    /// PUBLIC_DIAGNOSTIC_DEFAULT_OFF (STEP43.1): the only constructor <c>App.xaml.cs</c> ever
    /// calls -- wires the real production <see cref="SessionLockNotificationAdapter"/>/
    /// <see cref="ClipboardChangeMonitor"/>/<see cref="ComposerTextReader"/>/
    /// <see cref="ForegroundChangeMonitor"/> against the frozen production storage root, and enables
    /// the metadata-only diagnostic recorder ONLY when <see cref="DiagnosticsEnabledFromEnvironment"/>
    /// reports the explicit opt-in environment variable is set. A normal public launch (that
    /// variable unset, which is every real end user's machine) therefore never constructs
    /// <see cref="FileClipboardDiagnosticRecorder"/> at all -- no <c>%TEMP%\privon-diagnostic-*.log</c>
    /// file is ever created, no background writer thread is ever started, by default.
    /// </summary>
    public PrivonAppComposition()
        : this(ProductionStorageRootPath, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(), DiagnosticsEnabledFromEnvironment())
    {
    }

    // EXPLICIT_QA_DIAGNOSTICS_GATE mechanism (STEP43.1): a single environment-variable check,
    // evaluated once, only from the public production constructor above -- never read anywhere
    // else in this type, never read by BuildGraph itself (which only ever consults the already-
    // resolved _enableDiagnostics field). Deliberately NOT a settings file/registry key/UI toggle
    // -- "least invasive mechanism supported by the current architecture" per this STEP's own
    // instruction: a developer or manual-QA session opts in by setting
    // PRIVON_ENABLE_DIAGNOSTICS=1 in the environment before launching the exe, and nothing else
    // in this codebase ever sets it implicitly. Exact-match "1" only -- no "true"/"yes"/case-
    // insensitive parsing, matching this codebase's established preference for simple, explicit
    // checks over general-purpose config parsing.
    /// <summary>
    /// The composition an experimental opt-in host asks for through <see cref="PrivonOptInSession"/>: the shipped composition with the real
    /// production monitors and diagnostics policy (identical to the public constructor), plus the two opt-in delegates and the Settings country choice. It
    /// is an additional factory; the public constructor and every shipped path are untouched.
    /// </summary>
    internal static PrivonAppComposition CreateWithUsOptIn(
        string storageRootPath, Func<DetectionPipeline> pipelineSource, Func<UsReadinessReport> readinessSource) =>
        new(storageRootPath, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            DiagnosticsEnabledFromEnvironment(), pipelineSource, readinessSource, offerUnitedStatesChoice: true);

    /// <summary>
    /// The composition the SHIPPED startup (<c>App.OnStartup</c>) runs: the shipped composition with the real production monitors and diagnostics policy, plus
    /// the explicit U.S. opt-in (P1) -- a Settings control to turn U.S. detection on, a tray readiness line, and a pipeline that is the shipped one until the user
    /// has activated it. It changes no Korean / Global detection and activates nothing. If the opt-in layer cannot be built at all, this is exactly the
    /// plain shipped composition (no U.S. control is offered).
    /// </summary>
    internal static PrivonAppComposition CreateProduction()
    {
        UsGatedOptInOwner owner;
        JpGatedOptInOwner japan;
        UkGatedOptInOwner unitedKingdom;
        BrGatedOptInOwner brazil;
        InGatedOptInOwner india;
        CaGatedOptInOwner canada;
        AuGatedOptInOwner australia;
        try
        {
            owner = UsGatedOptInOwner.CreateProduction(PrivonLocalStore.OpenOrCreate(ProductionStorageRootPath));
            japan = JpGatedOptInOwner.CreateProduction(owner.Store!, owner);   // the very store the U.S. owner was built over (F-1)
            unitedKingdom = UkGatedOptInOwner.CreateProduction(owner.Store!, owner, japan);
            brazil = BrGatedOptInOwner.CreateProduction(owner.Store!, owner, japan, unitedKingdom);
            india = InGatedOptInOwner.CreateProduction(owner.Store!, owner, japan, unitedKingdom, brazil);
            canada = CaGatedOptInOwner.CreateProduction(owner.Store!, owner, japan, unitedKingdom, brazil, india);
            australia = AuGatedOptInOwner.CreateProduction(owner.Store!, owner, japan, unitedKingdom, brazil, india, canada);
        }
        catch
        {
            return new PrivonAppComposition();
        }

        return new PrivonAppComposition(
            ProductionStorageRootPath, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            DiagnosticsEnabledFromEnvironment(), usGatedOwner: owner, jpGatedOwner: japan, ukGatedOwner: unitedKingdom, brGatedOwner: brazil, inGatedOwner: india, caGatedOwner: canada, auGatedOwner: australia);
    }

    private static bool DiagnosticsEnabledFromEnvironment() =>
        Environment.GetEnvironmentVariable("PRIVON_ENABLE_DIAGNOSTICS") == "1";

    /// <summary>
    /// Test-only seam: lets a targeted regression supply an alternate storage root (e.g. a temp
    /// directory, or a deliberately-unusable path to force a storage-construction failure), an
    /// alternate <see cref="ISessionLockNotification"/> (a hand-written fake, to exercise this type's
    /// own callback wiring/ordering/failure handling without any real Windows session-lock delivery),
    /// and/or an already-<see cref="ClipboardChangeMonitor.Start"/>-ed / already-<see cref="ComposerTextReader.Start"/>-ed
    /// / already-<see cref="ForegroundChangeMonitor.Start"/>-ed instance (to deterministically
    /// reproduce the real, documented "second Start() always throws" failure this type's own rollback
    /// logic must handle) -- without a mocking framework and without bypassing the real production
    /// object graph for anything else. The production (public) constructor above always supplies
    /// fresh, unstarted real instances.
    ///
    /// <paramref name="enableDiagnostics"/> (STEP43.1) defaults to <see langword="false"/> -- every
    /// pre-STEP43.1 test call site that omits this argument keeps compiling and keeps behaving
    /// exactly as if diagnostics were disabled (which, as of this STEP, they always were by
    /// construction anyway -- see <see cref="_enableDiagnostics"/>'s own doc). A test that needs to
    /// exercise the EXPLICIT_QA_DIAGNOSTICS_GATE path passes <see langword="true"/> here directly --
    /// never via a real environment-variable mutation, which would be global, shared, process-wide
    /// mutable state unsafe to touch from a parallel test run.
    /// </summary>
    internal PrivonAppComposition(
        string storageRootPath,
        ISessionLockNotification sessionLockNotification,
        ClipboardChangeMonitor monitor,
        ComposerTextReader composerReader,
        ForegroundChangeMonitor foregroundChangeMonitor,
        bool enableDiagnostics = false,
        Func<DetectionPipeline>? detectionPipelineSource = null,
        Func<UsReadinessReport>? usReadinessSource = null,
        bool offerUnitedStatesChoice = false,
        UsGatedOptInOwner? usGatedOwner = null,
        JpGatedOptInOwner? jpGatedOwner = null,
        UkGatedOptInOwner? ukGatedOwner = null,
        BrGatedOptInOwner? brGatedOwner = null,
        InGatedOptInOwner? inGatedOwner = null,
        CaGatedOptInOwner? caGatedOwner = null,
        AuGatedOptInOwner? auGatedOwner = null)
    {
        ArgumentNullException.ThrowIfNull(storageRootPath);
        ArgumentNullException.ThrowIfNull(sessionLockNotification);
        ArgumentNullException.ThrowIfNull(monitor);
        ArgumentNullException.ThrowIfNull(composerReader);
        ArgumentNullException.ThrowIfNull(foregroundChangeMonitor);
        _storageRootPath = storageRootPath;
        _sessionLockNotification = sessionLockNotification;
        _monitor = monitor;
        _composerReader = composerReader;
        _foregroundChangeMonitor = foregroundChangeMonitor;
        _enableDiagnostics = enableDiagnostics;
        _detectionPipelineSource = detectionPipelineSource;
        _usReadinessSource = usReadinessSource;
        _offerUnitedStatesChoice = offerUnitedStatesChoice;

        if (usGatedOwner is not null)
        {
            // the shipped opt-in supplies all three itself: the gated pipeline, the gate-aware readiness and the Settings control
            if (detectionPipelineSource is not null || usReadinessSource is not null)
                throw new ArgumentException("A gated U.S. owner supplies the pipeline and the readiness itself.", nameof(usGatedOwner));
            _usGatedOwner = usGatedOwner;
            _detectionPipelineSource = usGatedOwner.CurrentPipeline;
            _usReadinessSource = () => UsReadinessAdapter.From(usGatedOwner.CurrentReadiness());
            _offerUnitedStatesChoice = true;
        }

        if (jpGatedOwner is not null)
        {
            // Japan is layered over the U.S. owner: it serves the pipeline (which already contains whatever the U.S. owner serves) and adds the control.
            if (usGatedOwner is null)
                throw new ArgumentException("A gated Japan owner is layered over the gated U.S. owner.", nameof(jpGatedOwner));
            _jpGatedOwner = jpGatedOwner;
            _detectionPipelineSource = jpGatedOwner.CurrentPipeline;
        }

        if (ukGatedOwner is not null)
        {
            // The UK is layered over the Japan owner (itself over the U.S. owner): it serves the pipeline (which already contains whatever those serve) and adds the control.
            if (usGatedOwner is null || jpGatedOwner is null)
                throw new ArgumentException("A gated United Kingdom owner is layered over the gated Japan and U.S. owners.", nameof(ukGatedOwner));
            _ukGatedOwner = ukGatedOwner;
            _detectionPipelineSource = ukGatedOwner.CurrentPipeline;
        }

        if (brGatedOwner is not null)
        {
            // Brazil is layered over the UK owner (itself over the Japan and U.S. owners).
            if (usGatedOwner is null || jpGatedOwner is null || ukGatedOwner is null)
                throw new ArgumentException("A gated Brazil owner is layered over the gated United Kingdom, Japan and U.S. owners.", nameof(brGatedOwner));
            _brGatedOwner = brGatedOwner;
            _detectionPipelineSource = brGatedOwner.CurrentPipeline;
        }

        if (inGatedOwner is not null)
        {
            // India is layered over the Brazil owner (itself over the UK, Japan and U.S. owners).
            if (usGatedOwner is null || jpGatedOwner is null || ukGatedOwner is null || brGatedOwner is null)
                throw new ArgumentException("A gated India owner is layered over the gated Brazil, United Kingdom, Japan and U.S. owners.", nameof(inGatedOwner));
            _inGatedOwner = inGatedOwner;
            _detectionPipelineSource = inGatedOwner.CurrentPipeline;
        }

        if (caGatedOwner is not null)
        {
            // Canada is layered over the Canada owner (itself over the Brazil, UK, Japan and U.S. owners).
            if (usGatedOwner is null || jpGatedOwner is null || ukGatedOwner is null || brGatedOwner is null || inGatedOwner is null)
                throw new ArgumentException("A gated Canada owner is layered over the gated India, Brazil, United Kingdom, Japan and U.S. owners.", nameof(caGatedOwner));
            _caGatedOwner = caGatedOwner;
            _detectionPipelineSource = caGatedOwner.CurrentPipeline;
        }

        if (auGatedOwner is not null)
        {
            // Australia is layered over the Canada owner (itself over the India, Brazil, UK, Japan and U.S. owners).
            if (usGatedOwner is null || jpGatedOwner is null || ukGatedOwner is null || brGatedOwner is null || inGatedOwner is null || caGatedOwner is null)
                throw new ArgumentException("A gated Australia owner is layered over the gated Canada, India, Brazil, United Kingdom, Japan and U.S. owners.", nameof(auGatedOwner));
            _auGatedOwner = auGatedOwner;
            _detectionPipelineSource = auGatedOwner.CurrentPipeline;
        }
    }

    /// <summary>
    /// The explicit opt-in pipeline delegate, or <see langword="null"/> for a shipped composition. Read by
    /// <see cref="PrivonAppUiBridge.CreateProduction"/> so the Settings consumer uses the same delegate as the processor.
    /// </summary>
    internal Func<DetectionPipeline>? DetectionPipelineSource => _detectionPipelineSource;

    /// <summary>The explicit opt-in U.S. readiness source, or <see langword="null"/> for a shipped composition (then nothing is displayed).</summary>
    internal Func<UsReadinessReport>? UsReadinessSource => _usReadinessSource;

    /// <summary>The protection status aggregator every composition builds once <see cref="Start"/> has built the graph (null before that).</summary>
    internal ClipboardProtectionStatusTracker? ProtectionStatus => _protectionStatus;

    /// <summary>Reachable once <see cref="Start"/> has completed successfully -- the future entry
    /// point a Runtime Decision UI will call <c>ResolveAsync</c> against. <see langword="null"/>
    /// before a successful <see cref="Start"/>.</summary>
    internal ClipboardDecisionActionResolver? Resolver => _resolver;

    /// <summary>The ONE foreground target capture the coordinator and the resolver already share; the decision prompt reads it only to remember the supported target it was shown for.</summary>
    internal IForegroundTargetCapture? TargetCapture => _targetCapture;

    /// <summary>Reachable once <see cref="Start"/> has completed successfully -- the future direct
    /// <c>VerifyAsync</c> entry point. <see langword="null"/> before a successful <see cref="Start"/>.</summary>
    internal ClipboardComposerVerifier? Verifier => _verifier;

    /// <summary>Phase 3C STEP40 -- reachable once <see cref="Start"/> has completed successfully,
    /// for <see cref="PrivonAppUiBridge.CreateProduction"/> to subscribe its
    /// <see cref="DecisionPromptCoordinator"/> against the SAME shared instance the coordinator
    /// itself already publishes through -- never a second, independent
    /// <see cref="ClipboardDecisionSessionPublisher"/>. <see langword="null"/> before a successful
    /// <see cref="Start"/>.</summary>
    internal ClipboardDecisionSessionPublisher? SessionPublisher => _sessionPublisher;

    /// <summary>Phase 3C STEP40 -- reachable once <see cref="Start"/> has completed successfully,
    /// exposed as the narrow <see cref="IClipboardDecisionScopeLifecycle"/> view for
    /// <see cref="PrivonAppUiBridge.CreateProduction"/>'s own staleness rechecks -- the SAME
    /// concrete <see cref="ClipboardDecisionScopeLifecycle"/> instance every other shared consumer
    /// already uses. <see langword="null"/> before a successful <see cref="Start"/>.</summary>
    internal IClipboardDecisionScopeLifecycle? Lifecycle => _lifecycle;

    /// <summary>PRIVON v0.2.1 Gate 3C -- reachable once <see cref="Start"/> has completed
    /// successfully, for <see cref="PrivonAppUiBridge.CreateProduction"/> to construct the ONE
    /// <see cref="SettingsCoordinator"/> against -- never a second, independently-constructed
    /// service over a different <see cref="PrivonLocalStore"/> instance. <see langword="null"/>
    /// before a successful <see cref="Start"/>.</summary>
    internal ProtectionCategorySettingsService? CategorySettingsService => _categorySettingsService;
    internal ReplacementLanguageService? ReplacementLanguageService => _replacementLanguageService;

    internal RestorationController? Restoration => _restoration;

    internal ResidualReminder? Reminder => _reminder;

    /// <summary>0.6.0: what the lifetime screen needs, once <see cref="Start"/> has completed; null before.</summary>
    internal LifetimeActions? LifetimeActions => _lifetimeSettings is not { } settings || _sessionVault is not { } vault || _cleanup is not { } cleanup
        || _copyRecords is not { } copies || _restoration is not { } restoration ? null : new LifetimeActions(
            () => settings.Current,
            chosen =>
            {
                vault.ExpireIfIdle();   // a session already past its limit is not brought back by a longer one
                settings.Save(chosen);
            },
            vault.Describe,
            () => _protectionStatus?.Current,
            () => (_sessionLockNotification as SessionLockNotificationAdapter)?.CoversSuspend ?? true,
            copies.List,
            copies.Delete,
            async asked =>
            {
                // copied again while the question was open: that newer copy was not asked about
                if (!ClipboardCleanupAction.StillAsked(asked, _monitor.CurrentSequenceNumber)) return CleanupResult.ClipboardChanged;
                // PRIVON's own restored copy carries the leave-alone marks: it is taken back first, so that it is not reported as another program's.
                bool heldCopy = restoration.HoldsCopy;
                if (heldCopy) await restoration.TakeBackAsync().ConfigureAwait(false);
                // without a take-back the content asked about is named; after one, what is there now is
                var result = await cleanup.ReplaceWithProtectedAsync(heldCopy ? 0 : asked).ConfigureAwait(false);
                // the take-back changed the clipboard: it is not said to have been left as it was (only when the copy is really gone)
                return ClipboardCleanupAction.AfterTakeBack(heldCopy, restoration.HoldsCopy, result);
            },
            () => System.Windows.MessageBox.Show(
                LifetimePresenter.ConfirmReplace, "PRIVON", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
                System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes,
            () => _monitor.CurrentSequenceNumber,
            restoration.ForgetAll,
            () => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ms-settings:clipboard") { UseShellExecute = true })?.Dispose(),
            () => restoration.HoldsCopy);

    internal ConnectionService? Connections => _connections;

    // 0.5.1: everything that decides what must be protected -- the settings, exceptions, trusted values and country choices PRIVON keeps, and the
    // values the user added this session. A change in any of them, from anywhere, makes the earlier paste allowances void.
    internal string PastePolicy() => PolicyStamp(_storageRootPath, _sessionVault?.UserValueCount ?? 0);

    internal static string PolicyStamp(string storageRoot, int userValues)
    {
        var stamp = new System.Text.StringBuilder().Append(userValues);
        foreach (var path in Directory.EnumerateFiles(storageRoot, "*.bin").Order(StringComparer.OrdinalIgnoreCase))
        {
            // shared so that a save replacing the file while it is being read is never made to fail
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            // the time of the save too: a file put back to what it was is still a change
            stamp.Append('|').Append(Path.GetFileName(path)).Append(':').Append(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file)))
                .Append(':').Append(File.GetLastWriteTimeUtc(path).Ticks);
        }
        return stamp.ToString();
    }

    // 0.5.1 (docs/app-connections.md §5). A pause means the user switched checking off, so it applies here too. A copy made a moment ago may still be
    // being checked, so the answer waits briefly for it.
    private async Task<bool> CheckPasteAsync(string hash)
    {
        for (int attempt = 0; attempt < 14; attempt++)
        {
            if (_protectionPause?.IsPaused == true) return true;
            if (_pasteLedger?.IsAllowed(hash) == true) return true;
            await Task.Delay(50).ConfigureAwait(false);
        }

        return false;
    }

    internal UiLanguageService? UiLanguageService => _uiLanguageService;

    internal ProtectionPause? ProtectionPause => _protectionPause;

    /// <summary>The United States choice service, or <see langword="null"/> unless the explicit internal opt-in was given (then Settings shows no country control).</summary>
    internal CountryChoiceService? CountryChoices => _countryChoiceService;

    /// <summary>PRIVON v0.2.1 Gate 3C -- reachable once <see cref="Start"/> has completed
    /// successfully, for the SAME reason as <see cref="CategorySettingsService"/>.
    /// <see langword="null"/> before a successful <see cref="Start"/>.</summary>
    internal UserExceptionService? SettingsUserExceptionService => _userExceptionService;

    /// <summary>PRIVON v0.2.1 Gate 3C -- the Settings UI's own honest degraded-state signal, sourced
    /// directly from <see cref="PrivonLocalStore.IsMasterKeyUnavailable"/> (no duplicate source of
    /// truth). <see langword="false"/> before a successful <see cref="Start"/> -- there is nothing
    /// degraded to report about a composition root that never finished constructing its Storage
    /// layer at all.</summary>
    internal bool IsMasterKeyUnavailable => _store?.IsMasterKeyUnavailable ?? false;

    /// <summary>PRIVON 0.3.1 Gate E5F -- reachable once <see cref="Start"/> has completed
    /// successfully, the one production <see cref="IWebClipboardAuthorizationSource"/> this
    /// composition ever constructs (see <see cref="_webAuthorizationSource"/>'s own doc). Returns the
    /// exact same instance on every read -- never a second, independently-constructed source.
    /// <see langword="null"/> before a successful <see cref="Start"/>. Existence alone never
    /// authorizes anything: authorization still requires an exact production extension origin and
    /// every decision-time identity/session/freshness witness.</summary>
    internal IWebClipboardAuthorizationSource? WebAuthorizationSource => _webAuthorizationSource;

    /// <summary>
    /// Single-use, matching every other <c>Start</c> in this codebase's own exact precedent (e.g.
    /// <see cref="ClipboardChangeMonitor.Start"/>/<see cref="ClipboardPrivacyCoordinator.Start"/>) --
    /// a second call always throws, regardless of whether the first succeeded or failed. See this
    /// type's own START_ORDER/STARTUP_FAILURE_ROLLBACK docs above for the full contract.
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_startCalled)
                throw new InvalidOperationException(
                    "Start has already been called on this PrivonAppComposition instance -- it is single-use.");
            _startCalled = true;
        }

        try
        {
            BuildGraph();
            _sessionLockNotification.Start();
            _composerReader.Start();
            _coordinator!.Start();

            // Gate 031F4.3 -- INITIAL_EPOCH established LAST, and only here. ClipboardPrivacyCoordinator
            // .Start() is what starts the foreground trigger (and therefore ForegroundChangeMonitor
            // .Start(), which blocks until SetWinEventHook has provably succeeded), so by this line the
            // native hook is live and every subsequent foreground transition is observed. Establishing
            // an epoch any earlier would let epoch 1 span a transition that occurred before the hook
            // existed -- the exact unobserved-startup-race the frozen
            // UNESTABLISHED_ZERO_UNTIL_CAPTURE policy exists to prevent.
            _epochTracker!.EstablishInitialEpoch();
        }
        catch
        {
            RollbackPartialStartup();
            throw;
        }

        // Gate 031F6I.1 -- Web channel host server, started only AFTER Windows protection above has
        // already fully succeeded. StartOrNull is fully self-contained and never throws, so a Web
        // server startup failure (e.g. the pipe endpoint cannot be derived) simply leaves _webServer
        // null; Windows protection, already running by this point, is entirely unaffected.
        //
        // Gate E5F SHARED_CHANNEL_TRUTH -- _webRegistry/_webManager (constructed earlier, in
        // BuildGraph, with no side effect of their own) are handed to StartOrNull here so the real Web
        // channel host server consults the exact same channel truth as the already-composed
        // _webAuthorizationSource above.
        _webServer = WebServerRuntime.StartOrNull(_webRegistry!, _webManager!);
        _hookServer = HookPipeServer.StartOrNull(HookPipeName.ForThisCopy(), _connections!.AnswerHook);

        // 0.5.0: a copy of original values left by an earlier run is removed, and an unused session ends on time.
        _ = _restoration!.CleanUpLeftoverAsync();
        var vault = _sessionVault!;
        _idleTimer = new System.Threading.Timer(_ => vault.ExpireIfIdle(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

        // 0.6.0 (docs/lifetime.md §7): old records and logs of PRIVON's own, off the start-up path.
        var copies = _copyRecords!;
        _ = Task.Run(() =>
        {
            Safe(() => copies.DeleteAbandoned(DateTime.UtcNow));
            Safe(() => DiagnosticLogCleanup.RunForThisUser());
        });
    }

    // Constructs the complete object graph -- store/processor first (so a storage-construction
    // failure leaves every direct-ownership field untouched, satisfying "no partial runtime"), then
    // the shared roots, then the App-owned adapters, then the coordinator/resolver themselves, then
    // (last, since it depends on _lifecycle/_verifier already existing) the session-lock callback
    // subscription. Nothing capable of raising a live callback (the session-lock notification, the
    // monitor, the composer reader) is STARTED here -- only constructed/subscribed.
    private void BuildGraph()
    {
        // F-1: with a gated U.S. owner the graph ADOPTS the store that owner was built over -- the production root is opened once, so Settings, the providers and the
        // detection see one answer (two opens of the same files can disagree about whether the master key was readable). Without one (every other construction,
        // and an owner built from bare sources) the graph opens the root itself, exactly as before. PrivonLocalStore holds no handle: there is nothing to dispose.
        var store = _usGatedOwner?.Store ?? PrivonLocalStore.OpenOrCreate(_storageRootPath);
        _store = store;
        var trustExceptionProvider = new TrustExceptionProvider(store);
        var categorySettingsProvider = new ProtectionCategorySettingsProvider(store);
        var userExceptionProvider = new UserExceptionProvider(store);
        _replacementLanguageService = new ReplacementLanguageService(store);
        _uiLanguageService = new UiLanguageService(store);
        Ui.Language = _uiLanguageService.Load();
        // 0.5.0 (docs/restoration.md §2): one session memory for this run, never stored. 0.6.0 (docs/lifetime.md §2): with the user's choice of its longest life.
        var lifetimeSettings = new LifetimeSettingsService(store);
        _lifetimeSettings = lifetimeSettings;
        _sessionVault = new SessionVault(() => TimeSpan.FromHours(lifetimeSettings.Current.SessionLimitHours));
        _protectionPause = new ProtectionPause();
        var processor = _detectionPipelineSource is null
            ? new ClipboardPrivacyProcessor(trustExceptionProvider, categorySettingsProvider, userExceptionProvider, _replacementLanguageService, _sessionVault)
            : new ClipboardPrivacyProcessor(_detectionPipelineSource, trustExceptionProvider, categorySettingsProvider, userExceptionProvider, _replacementLanguageService, _sessionVault);

        // PRIVON v0.2.1 Gate 3C -- the SAME store instance backs both the read-only providers above
        // (consumed by the clipboard-privacy pipeline) and these mutation-capable services (consumed
        // only by the Settings UI) -- never a second, independently-opened PrivonLocalStore.
        _categorySettingsService = new ProtectionCategorySettingsService(store);

        // 0.5.1 (docs/app-connections.md): the connections use this processor's own judgement.
        var pasteLedger = new PasteLedger(new Privon.Detection.Restoration.SteadyClock().Now, PastePolicy);
        processor.PasteLedger = pasteLedger;
        _pasteLedger = pasteLedger;
        _sessionVault!.Ended += (_, _) => pasteLedger.Clear();   // "forget now" and the idle limit end what was checked too
        var replacementLanguage = _replacementLanguageService;
        _copyRecords = new CopyRecordStore(Path.Combine(_storageRootPath, "copies"));
        _connections = new ConnectionService(
            processor.FindSensitive, replacementLanguage.Load, new DiskWorkspaceFiles(), _copyRecords, ClaudeSettingsFile.ForCurrentUser(), Environment.ProcessPath);
        _userExceptionService = new UserExceptionService(store);
        _countryChoiceService = !_offerUnitedStatesChoice
            ? null
            : _usGatedOwner is { } gated ? CountryChoiceService.ForShippedOptIn(store, () => gated.AuthorityUsable, offerJapan: _jpGatedOwner is not null, offerUk: _ukGatedOwner is not null, offerBr: _brGatedOwner is not null, offerIn: _inGatedOwner is not null, offerCa: _caGatedOwner is not null, offerAu: _auGatedOwner is not null) : new CountryChoiceService(store);

        _operationGate = new ClipboardOperationGate();
        _lifecycle = new ClipboardDecisionScopeLifecycle();

        var readTransport = new ClipboardReadTransport(_monitor);
        var writeTransport = new ClipboardWriteTransport(_monitor);
        var composerReadTransport = new ComposerReadTransport(_composerReader);
        _targetCapture = new ForegroundTargetCapture();
        // Phase 0.2E: the second, independent trigger -- wraps this instance's own directly-owned
        // _foregroundChangeMonitor (never a second, freshly-constructed ForegroundChangeMonitor) so
        // that SESSION_LOCK/SHUTDOWN_ORDER's direct _foregroundChangeMonitor.Dispose() call and this
        // trigger's own Start()/Stop() (invoked entirely from inside ClipboardPrivacyCoordinator.Start/
        // PerformCleanup, never by this type directly -- see this type's own START_ORDER doc) are
        // always operating on the exact SAME underlying native monitor.
        var foregroundTrigger = new ClipboardForegroundTrigger(_foregroundChangeMonitor);

        // Gate 031F4.3 -- constructed here, BEFORE the coordinator below, so that its own
        // constructor-time subscription to foregroundTrigger.Changed strictly precedes the
        // coordinator's (which subscribes during ClipboardPrivacyCoordinator.Start). Both handlers
        // run synchronously on the foreground monitor's single owner thread, so subscription order
        // IS invocation order: the epoch has already advanced for a given foreground signal by the
        // time the coordinator's own handling of that same signal runs. No epoch is established
        // here -- see Start(), which does that only after the native hook is provably live.
        _epochTracker = new ForegroundEpochTracker(foregroundTrigger);

        // Gate E5F SHARED_CHANNEL_TRUTH -- constructed here (construction alone has no side effect;
        // see this type's own _webRegistry/_webManager doc above), so the SAME instances can later be
        // handed to WebServerRuntime.StartOrNull in Start(), after Windows protection has fully
        // succeeded. _webAuthorizationSource is built against these plus the already-constructed
        // _targetCapture/_epochTracker, and is the ONE instance threaded into both the coordinator and
        // the resolver below.
        _webRegistry = new WebChannelRegistry();
        _webManager = new WebChannelManager(_webRegistry);
        _webManager.PasteCheck = CheckPasteAsync;
        _webAuthorizationSource = new WebClipboardAuthorizationSource(_webManager, _webRegistry, _targetCapture, _epochTracker);

        _verifier = new ClipboardComposerVerifier(_lifecycle, composerReadTransport, _operationGate);

        var sessionValues = _sessionVault!;
        _sessionPublisher = new ClipboardDecisionSessionPublisher(_lifecycle, () => sessionValues.Ends);

        // PUBLIC_DIAGNOSTIC_DEFAULT_OFF (STEP43.1): FileClipboardDiagnosticRecorder is now
        // constructed -- and _monitor.DiagnosticObserved/WriteDiagnosticObserved are now
        // subscribed -- ONLY when _enableDiagnostics is true. _diagnostics stays null on every
        // normal public launch: no FileStream is opened, no background writer Task is started (see
        // FileClipboardDiagnosticRecorder's own constructor -- both happen unconditionally the
        // instant the type is constructed, so skipping construction entirely, not merely skipping
        // the file-open, is what this gate actually needs to guarantee). When explicitly enabled
        // (EXPLICIT_QA_DIAGNOSTICS_GATE, see _enableDiagnostics's own doc), behavior is unchanged
        // from before this STEP: a fresh, per-process, metadata-only diagnostic log under the local
        // temp directory, routing both Windows-layer, native-boundary diagnostics (native
        // WM_CLIPBOARDUPDATE -> self-write-suppression decision -> Changed delivery; the
        // guarded-write sequence-attribution boundary) into the SAME file the App-layer trace
        // writes to -- see FileClipboardDiagnosticRecorder's own TWO_LAYER_SINK doc for why the
        // three event schemas are still never merged into one type. _monitor is disposed together
        // with this whole composition (see SHUTDOWN_ORDER above), so no explicit unsubscription is
        // needed when enabled -- once Dispose stops the owner thread, no further
        // DiagnosticObserved/WriteDiagnosticObserved invocation can occur.
        if (_enableDiagnostics)
        {
            _diagnostics = new FileClipboardDiagnosticRecorder(FileClipboardDiagnosticRecorder.CreateDefaultFilePath());
            _monitor.DiagnosticObserved += (_, windowsEvent) => _diagnostics.RecordWindowsEvent(windowsEvent);
            _monitor.WriteDiagnosticObserved += (_, writeEvent) => _diagnostics.RecordWriteDiagnosticEvent(writeEvent);

            // 041-JP-TRIGGER-03 (non-release diagnostic): the foreground monitor's own observations, into the same file. Subscribed here, in
            // BuildGraph, i.e. strictly before the monitor is started, so its hook counters are enabled before the hook exists.
            _foregroundChangeMonitor.DiagnosticObserved += (_, foregroundEvent) => _diagnostics.RecordForegroundEvent(foregroundEvent);
        }

        // 0.6.0 (docs/lifetime.md §5): the reminder hears the same events as the protection status. It reads the clipboard only through the clean-up action.
        _reminder = new ResidualReminder(
            () => lifetimeSettings.Current, () => _monitor.CurrentSequenceNumber,
            (sequence, stillWanted) => _cleanup is { } action ? action.HoldsPersonalInformationAsync(sequence, stillWanted) : Task.FromResult(false),
            () => _protectionPause?.IsPaused == true, _diagnostics);
        var reminder = _reminder;
        _monitor.Changed += (_, notification) => reminder.OnCopy(notification);
        _sessionVault.Ended += (_, _) => reminder.Cancel();
        lifetimeSettings.Changed += (_, _) => { if (lifetimeSettings.Current.ReminderMinutes is null) reminder.Cancel(); };
        _protectionPause.Changed += (_, _) => { if (_protectionPause?.IsPaused == true) reminder.Cancel(); };

        _protectionStatus = new ClipboardProtectionStatusTracker(reminder);

        _coordinator = new ClipboardPrivacyCoordinator(
            readTransport,
            _targetCapture,
            processor,
            writeTransport,
            _lifecycle,
            _sessionPublisher,
            _operationGate,
            _verifier,
            _verifier,
            diagnostics: (IClipboardDiagnosticRecorder?)_protectionStatus ?? _diagnostics,
            foregroundTrigger: foregroundTrigger,
            webAuthorizationSource: _webAuthorizationSource,
            intakeDiagnostics: _enableDiagnostics,
            isPaused: () => _protectionPause?.IsPaused == true);

        var coordinator = _coordinator;
        _restoration = new RestorationController(
            _sessionVault, _operationGate, _targetCapture, readTransport, new MonitorPrivateClipboard(_monitor), coordinator.NoteOwnClipboardWrite,
            copyLifetime: () => TimeSpan.FromSeconds(lifetimeSettings.Current.RestoreCopySeconds));
        _cleanup = new ClipboardCleanupAction(readTransport, writeTransport, _operationGate, _targetCapture, processor, coordinator.NoteOwnProtectedWrite,
            () => _monitor.IsCurrentContentMarkedToBeLeftAlone, _monitor.ReadTextSnapshotIfStillWantedAsync,
            currentSequence: () => _monitor.CurrentSequenceNumber);
        _protectionPause.Resumed += (_, _) => coordinator.Reevaluate();

        _resolver = new ClipboardDecisionActionResolver(
            _operationGate,
            _lifecycle,
            _targetCapture,
            readTransport,
            writeTransport,
            processor,
            _verifier,
            webAuthorizationSource: _webAuthorizationSource,
            // DECISION_TERMINAL_STATUS -- the same tracker the coordinator reports to, so a decision's outcome reaches the status the user sees.
            diagnostics: _protectionStatus);

        DropPendingDecisionWhenSessionEnds(_sessionVault!, _lifecycle);

        // SESSION_LOCK_CALLBACK subscription -- last, since it closes over _lifecycle/_verifier,
        // which must already exist. Not started here (Start() is called separately, strictly before
        // the composer reader/coordinator, in the caller) -- subscribing alone raises nothing.
        _sessionLockNotification.Locked += OnSessionLocked;
        _sessionLockNotification.Suspending += OnSuspending;
    }

    // 0.6.0 (docs/lifetime.md §3): the values a decision waits on are session values too. "Forget now", the idle limit, the longest a session may last and a
    // lock drop them; the clipboard is looked at afresh the next time a supported app comes to the front.
    internal static void DropPendingDecisionWhenSessionEnds(Privon.Detection.Restoration.SessionVault vault, ClipboardDecisionScopeLifecycle lifecycle) =>
        vault.Ended += (_, _) =>
        {
            if (lifecycle.HasActiveScope) lifecycle.Reset();
        };

    // 0.6.0 (docs/lifetime.md §4): the computer is about to sleep. The session memory is already dropped (Locked); give the take-back of a copy of original
    // values a moment before it does. What could not be taken back is retried when the computer wakes.
    private void OnSuspending(object? sender, EventArgs e) => Safe(() => _restoration?.WaitForCleanupAsync().Wait(TimeSpan.FromSeconds(1)));

    // SESSION_LOCK_CALLBACK (Phase 3C STEP37/STEP37.1, frozen): runs synchronously on
    // ISessionLockNotification's own underlying owner thread. Exactly these two calls, in exactly
    // this order, then return -- no operation-gate acquisition, no UIA, no clipboard access, no
    // Storage mutation, no logging. See this type's own class doc for the full frozen contract.
    private void OnSessionLocked(object? sender, EventArgs e)
    {
        _lifecycle!.Reset();
        _verifier!.InvalidatePending();
        EndSessionMemory();
    }

    // 0.5.0 (docs/restoration.md §2, §6): a lock, a logoff and an exit drop the session memory; every copy of original values PRIVON placed is taken back
    // (that part runs on its own, so the lock callback does not wait for the clipboard). A pause ends too -- after the memory, so the look it asks for sees none.
    private void EndSessionMemory()
    {
        _pasteLedger?.Clear();
        _sessionVault?.Clear();
        _protectionPause?.Resume();
    }

    /// <summary>
    /// 0.5.0: the user session or PRIVON is ending. Waits, for a bounded time, until copies of original values are taken back. True when one may still be on the
    /// clipboard, so the caller can tell the user while it still can.
    /// </summary>
    internal bool EndSession()
    {
        EndSessionMemory();
        if (_restoration is not { } restoration) return false;
        bool finished = restoration.WaitForCleanupAsync().Wait(TimeSpan.FromSeconds(3));
        return !finished || restoration.HoldsCopy;
    }

    // STARTUP_FAILURE_ROLLBACK -- every step independently swallowed (the ORIGINAL startup exception,
    // not a cleanup failure, is what Start() rethrows) and safe to run against a partially-built graph
    // (any field never reached during BuildGraph/start is simply null and skipped). The session-lock
    // observer is unsubscribed/stopped FIRST -- it was the first thing started, and no lock callback
    // may fire into a lifecycle/verifier this method is about to tear down. Every direct-ownership
    // field is nulled out afterward -- a failed Start() must never leave Resolver/Verifier exposing a
    // coordinator/resolver built on top of a monitor/reader this instance no longer stands behind
    // ("no degraded success state").
    private void RollbackPartialStartup()
    {
        Safe(() =>
        {
            _sessionLockNotification.Locked -= OnSessionLocked;
            _sessionLockNotification.Suspending -= OnSuspending;
            _sessionLockNotification.Stop();
        });
        Safe(() => _reminder?.Dispose());
        Safe(() => _restoration?.Dispose());
        Safe(() => _protectionPause?.Dispose());
        Safe(() => _idleTimer?.Dispose());
        Safe(() => _coordinator?.Dispose());
        Safe(() => _verifier?.InvalidatePending());
        Safe(() => _lifecycle?.Reset());
        Safe(() => _composerReader.Dispose());
        Safe(() => _monitor.Dispose());
        Safe(() => _foregroundChangeMonitor.Dispose());
        Safe(() => _epochTracker?.Dispose());
        Safe(() => _targetCapture?.Dispose());
        Safe(() => _operationGate?.Dispose());
        Safe(() => _diagnostics?.Dispose());
        Safe(() => _protectionStatus?.Dispose());

        _coordinator = null;
        _restoration = null;
        _protectionPause = null;
        _sessionVault = null;
        _idleTimer = null;
        _lifetimeSettings = null;
        _reminder = null;
        _cleanup = null;
        _copyRecords = null;
        _epochTracker = null;
        _resolver = null;
        _sessionPublisher = null;
        _verifier = null;
        _lifecycle = null;
        _targetCapture = null;
        _operationGate = null;
        _diagnostics = null;
        _categorySettingsService = null;
        _replacementLanguageService = null;
        _uiLanguageService = null;
        _userExceptionService = null;
        _countryChoiceService = null;
        _store = null;
        _webAuthorizationSource = null;
        _webManager = null;
        _webRegistry = null;
    }

    /// <summary>
    /// SHUTDOWN_ORDER / SENSITIVE_STATE_DISCARD (frozen, see this type's own class doc). Idempotent
    /// once every step has succeeded; a failure in one step never prevents the remaining steps from
    /// running, but this instance is only marked fully disposed once ALL of them succeeded -- a later
    /// call after a failure genuinely retries, matching this codebase's established
    /// DISPOSE_FAILURE_BEHAVIOR discipline (e.g. <see cref="ClipboardChangeMonitor.Dispose"/>). Safe
    /// to call even if <see cref="Start"/> was never called or failed (every direct-ownership field is
    /// then either unstarted-but-safe-to-dispose or still null).
    /// </summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
        }

        Exception? firstFailure = null;
        void Step(Action action)
        {
            try { action(); }
            catch (Exception ex) { firstFailure ??= ex; }
        }

        // Gate 031F6I.1 -- Web server teardown FIRST (stops admitting new Web sessions immediately),
        // fully contained by the same Step() swallowing every other step already relies on: a Web
        // teardown failure (the frozen accept-loop-join-timeout InvalidOperationException) still lets
        // every Windows teardown step below run to completion (Gate 031F6I.1 B2) -- it only becomes
        // firstFailure, surfaced to the caller after everything else has already torn down.
        Step(() => _hookServer?.Dispose());
        Step(() => _webServer?.Dispose());

        Step(() =>
        {
            _sessionLockNotification.Locked -= OnSessionLocked;
            _sessionLockNotification.Suspending -= OnSuspending;
            _sessionLockNotification.Stop();
        });
        Step(() => _reminder?.Dispose());
        Step(() => _ = EndSession());   // while the clipboard monitor still runs
        Step(() => _restoration?.Dispose());
        Step(() => _protectionPause?.Dispose());
        Step(() => _idleTimer?.Dispose());
        Step(() => _coordinator?.Dispose());
        Step(() => _verifier?.InvalidatePending());
        Step(() => _lifecycle?.Reset());
        Step(() => _composerReader.Dispose());
        Step(() => _monitor.Dispose());
        Step(() => _foregroundChangeMonitor.Dispose());
        Step(() => _epochTracker?.Dispose());
        Step(() => _targetCapture?.Dispose());
        Step(() => _operationGate?.Dispose());
        Step(() => _diagnostics?.Dispose());
        Step(() => _auGatedOwner?.Dispose());      // the top layer first
        Step(() => _caGatedOwner?.Dispose());      // the top layer first
        Step(() => _inGatedOwner?.Dispose());
        Step(() => _brGatedOwner?.Dispose());
        Step(() => _ukGatedOwner?.Dispose());
        Step(() => _jpGatedOwner?.Dispose());
        Step(() => _usGatedOwner?.Dispose());

        if (firstFailure is not null)
        {
            ExceptionDispatchInfo.Capture(firstFailure).Throw();
        }

        lock (_gate)
        {
            _disposed = true;
        }
    }

    private static void Safe(Action action)
    {
        try { action(); }
        catch
        {
            // STARTUP_FAILURE_ROLLBACK: a cleanup failure here must never replace the original
            // startup exception Start() is already unwinding with.
        }
    }
}
