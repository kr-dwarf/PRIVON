using Privon.App;
using Privon.BrProductIntegration;
using Privon.InProductIntegration;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.4, IN-WP01). The shipped India opt-in: until the user has explicitly activated India detection the product serves exactly what it
// served before, and no India detector exists; an intact activation hands the decision to the same per-country choice contract the other packs follow; an activation
// that cannot be verified keeps India off and says so. The packs are independent in the store, in the pipeline and on the screen.
//
// Real: the store (real files, real key), the four gated owners, the CountryChoiceService, the SettingsCoordinator, the real DetectionPipeline and the real
// ClipboardPrivacyProcessor. Simulated: the user. No real composition (see InCompositionTests, isolated QA account only).
public sealed class InShippedOptInTests : IDisposable
{
    private const string InText =
        "Rahul Sharma S/o Ramesh Kumar\nAadhaar: 2341 2341 2346\nPAN: ABCPD1234E\nMobile: +91 98765 43210\nUPI ID: rahul@okaxis";
    private const string BrText = "Nome completo: Maria da Silva\nCPF: 111.444.777-35\nCelular: (11) 91234-5678";
    private const string UkText = "National Insurance number: AB 12 34 56 C\nTel: 020 7946 0123";
    private const string JapanText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 090-1234-5678";
    private const string UsText = "SSN: 321-54-9876";
    private const string Korean = "연락처 010-1234-5678 이메일 user@example.test 901231-1234567 카드 4111 1111 1111 1111 서버 192.168.10.20";

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "InShippedOptIn", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string ActivationFile => Path.Combine(_root, "country-activation.bin");

    private string ChoiceFile => Path.Combine(_root, "country-settings.bin");

    private sealed class Rig(PrivonLocalStore store, UsGatedOptInOwner us, JpGatedOptInOwner jp, UkGatedOptInOwner uk, BrGatedOptInOwner br, InGatedOptInOwner india, CountryChoiceService service)
    {
        public PrivonLocalStore Store { get; } = store;
        public UsGatedOptInOwner Us { get; } = us;
        public JpGatedOptInOwner Jp { get; } = jp;
        public UkGatedOptInOwner Uk { get; } = uk;
        public BrGatedOptInOwner Br { get; } = br;
        public InGatedOptInOwner In { get; } = india;
        public CountryChoiceService Service { get; } = service;
    }

    private Rig Open(PrivonLocalStore? store = null)
    {
        store ??= PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var uk = UkGatedOptInOwner.CreateProduction(store, us, jp);
        _disposables.Add(us);
        _disposables.Add(jp);
        _disposables.Add(uk);
        var br = BrGatedOptInOwner.CreateProduction(store, us, jp, uk);
        _disposables.Add(br);
        var india = InGatedOptInOwner.CreateProduction(store, us, jp, uk, br);
        _disposables.Add(india);
        return new Rig(store, us, jp, uk, br, india, CountryChoiceService.ForShippedOptIn(store, () => us.AuthorityUsable, offerJapan: true, offerUk: true, offerBr: true, offerIn: true));
    }

    private static int BrHits(DetectionPipeline p, string text = BrText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("br.", StringComparison.Ordinal));

    private static int UkHits(DetectionPipeline p, string text = UkText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));

    private static int InHits(DetectionPipeline p, string text = InText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("in.", StringComparison.Ordinal));

    private static int JpHits(DetectionPipeline p, string text = JapanText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));

    private static int UsHits(DetectionPipeline p, string text = UsText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("us.", StringComparison.Ordinal));

    private static string Key(DetectionCandidate c) => $"{c.PiiType}|{c.Span}|{c.Canonical?.Value}|{c.RiskLevel}";

    private static List<string> Keys(DetectionPipeline p, string text) => p.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();

    private static InChoiceView View(Rig rig) => rig.Service.ViewIn(rig.Store.IsMasterKeyUnavailable)!;

    // ===== not selected =========================================================================================================

    [Fact]
    public void NotSelected_NoIndiaDetectorRuns_NothingIsWritten_AndThePipelineIsTheUkOwnersOwn()
    {
        var rig = Open();

        Assert.Equal(InOptInGate.NotSelected, rig.In.CurrentGate());
        Assert.Same(rig.Br.CurrentPipeline(), rig.In.CurrentPipeline());
        Assert.Equal(0, InHits(rig.In.CurrentPipeline()));
        Assert.False(File.Exists(ActivationFile));
        Assert.False(File.Exists(ChoiceFile));
    }

    [Fact]
    public void NotSelected_EveryOtherText_IsExactlyTheShippedDefault()
    {
        var rig = Open();
        var shipped = DetectionPipeline.CreateDefault();

        foreach (var text in new[] { Korean, JapanText, UsText, UkText, InText })
        {
            Assert.Equal(Keys(shipped, text), Keys(rig.In.CurrentPipeline(), text));
        }
    }

    [Fact]
    public void NotSelected_TheControlIsUncheckedNotSelectedAndEditable()
    {
        var rig = Open();
        Assert.True(rig.Service.InOffered);

        var view = View(rig);
        Assert.False(view.Enabled);
        Assert.Equal(InOptInGate.NotSelected, view.Gate);
        Assert.True(view.Editable);
    }

    [Fact]
    public void AStoredOnChoiceWithoutAnActivation_IsNotAnActivation()
    {
        PrivonLocalStore.OpenOrCreate(_root).SaveCountryChoice("India", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        var rig = Open();

        Assert.Equal(InOptInGate.NotSelected, rig.In.CurrentGate());
        Assert.Equal(0, InHits(rig.In.CurrentPipeline()));
        Assert.False(View(rig).Enabled);
    }

    // ===== turning it on / off through the service ==============================================================================

    [Fact]
    public void TurningIndiaOn_RecordsChoiceThenActivation_AndTheVeryNextScanRunsIndia()
    {
        var rig = Open();

        var read = rig.Service.SetIn(true);

        Assert.Equal(CountryChoiceState.On, read.State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("India").State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryActivation("India").State);
        Assert.Equal(InOptInGate.OptedIn, rig.In.CurrentGate());
        Assert.True(InHits(rig.In.CurrentPipeline()) >= 4);

        var view = View(rig);
        Assert.True(view.Enabled);
        Assert.Equal(InOptInGate.OptedIn, view.Gate);
    }

    [Fact]
    public void TurningIndiaOn_DoesNotTouchTheOtherCountriesRecords_NorTurnOnTheirDetection()
    {
        var rig = Open();

        rig.Service.SetIn(true);

        foreach (var country in new[] { "UnitedStates", "Japan", "UnitedKingdom", "Brazil" })
        {
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice(country).State);
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation(country).State);
        }

        Assert.Equal(UsOptInGate.NotSelected, rig.Us.CurrentGate());
        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Equal(UkOptInGate.NotSelected, rig.Uk.CurrentGate());
        Assert.Equal(BrOptInGate.NotSelected, rig.Br.CurrentGate());
        Assert.Equal(0, BrHits(rig.In.CurrentPipeline()));
        Assert.Equal(0, UkHits(rig.In.CurrentPipeline()));
        Assert.Equal(0, UsHits(rig.In.CurrentPipeline()));
        Assert.Equal(0, JpHits(rig.In.CurrentPipeline()));
        Assert.False(rig.Service.ViewUnitedStates(rig.Store.IsMasterKeyUnavailable).Enabled);
        Assert.False(rig.Service.ViewJapan(rig.Store.IsMasterKeyUnavailable)!.Enabled);
    }

    [Fact]
    public void TurningTheOtherPacksOn_DoesNotTouchIndiaRecords_NorTurnOnIndiaDetection()
    {
        var rig = Open();

        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);
        rig.Service.SetUk(true);
        rig.Service.SetBr(true);

        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("India").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("India").State);
        Assert.Equal(InOptInGate.NotSelected, rig.In.CurrentGate());
        Assert.Equal(0, InHits(rig.In.CurrentPipeline()));
        Assert.True(BrHits(rig.In.CurrentPipeline()) >= 1);
        Assert.True(UsHits(rig.In.CurrentPipeline()) >= 1);
        Assert.True(JpHits(rig.In.CurrentPipeline()) >= 3);
        Assert.True(UkHits(rig.In.CurrentPipeline()) >= 2);
        Assert.False(View(rig).Enabled);
    }

    [Fact]
    public void AllPacksOn_RunAll_AndEachOffSwitchStopsOnlyItsOwn()
    {
        var rig = Open();
        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);
        rig.Service.SetUk(true);
        rig.Service.SetBr(true);
        rig.Service.SetIn(true);
        string all = UsText + "\n" + JapanText + "\n" + UkText + "\n" + BrText + "\n" + InText;

        var p = rig.In.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.True(UkHits(p, all) >= 2);
        Assert.True(BrHits(p, all) >= 2);
        Assert.True(InHits(p, all) >= 4);

        rig.Service.SetIn(false);
        p = rig.In.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.Equal(0, InHits(p, all));
        Assert.Equal(InOptInGate.OptedIn, View(rig).Gate);                  // still activated; the user turned it off
        Assert.False(View(rig).Enabled);

        rig.Service.SetIn(true);
        rig.Service.SetJapan(false);
        rig.Service.SetUnitedStates(false);
        p = rig.In.CurrentPipeline();
        Assert.Equal(0, UsHits(p, all));
        Assert.Equal(0, JpHits(p, all));
        Assert.True(InHits(p, all) >= 4);
    }

    [Fact]
    public void TurningIndiaOnAndOffAndOn_EndsOn_AndARepeatedRequestWritesNothingNew()
    {
        var rig = Open();
        rig.Service.SetIn(true);
        var before = File.ReadAllBytes(ChoiceFile);

        rig.Service.SetIn(true);                                            // repeated: nothing to write
        Assert.Equal(before, File.ReadAllBytes(ChoiceFile));

        rig.Service.SetIn(false);
        Assert.Equal(CountryChoiceState.Off, rig.Store.LoadCountryChoice("India").State);
        rig.Service.SetIn(true);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("India").State);
        Assert.True(InHits(rig.In.CurrentPipeline()) >= 4);
    }

    // ===== the choice survives a restart; a damaged record is never read as ON ==================================================

    [Fact]
    public void TheChoiceSurvivesARestart_ANewStoreAndNewOwnersSeeTheSameState()
    {
        Open().Service.SetIn(true);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(InOptInGate.OptedIn, restarted.In.CurrentGate());
        Assert.True(View(restarted).Enabled);
        Assert.True(InHits(restarted.In.CurrentPipeline()) >= 4);
    }

    [Fact]
    public void ACorruptActivationRecord_KeepsIndiaOff_IsReportedUnverifiable_AndEveryOtherProtectionKeepsRunning()
    {
        var rig = Open();
        rig.Service.SetIn(true);
        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(InOptInGate.Unverifiable, restarted.In.CurrentGate());
        Assert.Equal(0, InHits(restarted.In.CurrentPipeline()));
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.In.CurrentPipeline(), Korean));

        var view = View(restarted);
        Assert.False(view.Enabled);
        Assert.Equal(InOptInGate.Unverifiable, view.Gate);
        Assert.True(view.Editable);                                         // the user can enable it again, which records it anew
        restarted.Service.SetIn(true);
        Assert.Equal(InOptInGate.OptedIn, restarted.In.CurrentGate());
    }

    [Fact]
    public void ACorruptActivationFile_TakesEveryCountrysGateDown_ButNeverAnyKoreanOrGlobalProtection()
    {
        var rig = Open();
        rig.Service.SetIn(true);
        rig.Service.SetJapan(true);
        File.WriteAllBytes(ActivationFile, [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.NotEqual(InOptInGate.OptedIn, restarted.In.CurrentGate());
        Assert.NotEqual(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.In.CurrentPipeline(), Korean));
    }

    [Fact]
    public void ACorruptCountryChoiceRecord_AfterActivation_KeepsIndiaRunning_FailTowardProtection()
    {
        var rig = Open();
        rig.Service.SetIn(true);
        File.WriteAllBytes(ChoiceFile, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(InOptInGate.OptedIn, restarted.In.CurrentGate());
        Assert.True(InHits(restarted.In.CurrentPipeline()) >= 4);           // only an authenticated Off stops a pack
        Assert.True(View(restarted).Enabled);
    }

    // ===== the service refuses what is not offered ===============================================================================

    [Fact]
    public void AServiceBuiltWithoutIndia_OffersNoControl_AndRefusesToStoreAChoice()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var service = CountryChoiceService.ForShippedOptIn(store, () => true, offerJapan: true);

        Assert.False(service.InOffered);
        Assert.Null(service.ViewIn(false));
        Assert.Null(service.ReadInReadiness(false));
        Assert.Throws<InvalidOperationException>(() => service.SetIn(true));
        Assert.False(File.Exists(ChoiceFile));
        Assert.False(File.Exists(ActivationFile));
    }

    private sealed class FailingChoiceStore : ICountryChoiceStore
    {
        public CountryChoiceRead Load(string country) => new(CountryChoiceState.Missing, 0);

        public void Save(string country, bool enabled, CountryChoiceOrigin origin) => throw new IOException("disk full");
    }

    private sealed class MemoryActivation : ICountryActivationStore
    {
        public int Saves;

        public CountryChoiceRead Load(string country) => new(CountryChoiceState.Missing, 0);

        public void Save(string country, CountryChoiceOrigin origin) => Saves++;
    }

    [Fact]
    public void AFailedSave_StoresNoActivation_AndTheErrorSurfaces()
    {
        var activation = new MemoryActivation();
        var service = new CountryChoiceService(new FailingChoiceStore(), activation, () => true, offerJapan: true, offerIn: true);

        Assert.Throws<IOException>(() => service.SetIn(true));
        Assert.Equal(0, activation.Saves);                                  // the choice failed first, so no activation was recorded
    }

    // ===== the Settings coordinator ===============================================================================================

    private sealed class SettingsRig
    {
        public required Rig Rig;
        public required SettingsCoordinator Coordinator;
        public required FakeSettingsSurface Surface;
        public int Changed;
        public int SaveFailed;
    }

    private SettingsRig OpenSettings(bool offerIn = true)
    {
        var rig = Open();
        var surface = new FakeSettingsSurface();
        var service = offerIn ? rig.Service : CountryChoiceService.ForShippedOptIn(rig.Store, () => rig.Us.AuthorityUsable, offerJapan: true);
        var coordinator = new SettingsCoordinator(
            new ProtectionCategorySettingsService(rig.Store), new UserExceptionService(rig.Store), DetectionPipeline.CreateDefault(),
            () => rig.Store.IsMasterKeyUnavailable, () => surface, new NativeMessagingHostRegistrationCoordinator(new FakeNativeMessagingHostRegistrationEnvironment()),
            countryChoices: service);
        _disposables.Add(coordinator);
        var settings = new SettingsRig { Rig = rig, Coordinator = coordinator, Surface = surface };
        coordinator.CountryChoiceChanged += (_, _) => Interlocked.Increment(ref settings.Changed);
        coordinator.CountryChoiceSaveFailed += (_, _) => Interlocked.Increment(ref settings.SaveFailed);
        coordinator.ShowRequested();
        return settings;
    }

    [Fact]
    public void TheSurfaceIsToldAboutIndia_AsUncheckedNotSelected_WhenOpened()
    {
        var s = OpenSettings();

        var shown = s.Surface.LastRenderedState!.InChoice!;
        Assert.False(shown.Enabled);
        Assert.Equal(InOptInGate.NotSelected, shown.Gate);
        Assert.Equal(1, s.Surface.InToggleSubscriberCount);
    }

    [Fact]
    public void AIndiaToggleFromTheSurface_IsStored_Rendered_AndAnnounced()
    {
        var s = OpenSettings();

        s.Surface.RaiseInToggleRequested(true);

        Assert.Equal(InOptInGate.OptedIn, s.Rig.In.CurrentGate());
        Assert.True(s.Surface.LastRenderedState!.InChoice!.Enabled);
        Assert.Null(s.Surface.LastRenderedState.StatusMessage);
        Assert.Equal(1, s.Changed);
        Assert.False(s.Surface.LastRenderedState.UnitedStatesChoice!.Enabled);   // the other packs are untouched on screen too
        Assert.False(s.Surface.LastRenderedState.JapanChoice!.Enabled);

        s.Surface.RaiseInToggleRequested(false);
        Assert.False(s.Surface.LastRenderedState!.InChoice!.Enabled);
        Assert.Equal(2, s.Changed);
    }

    [Fact]
    public void AUsOrJapanToggle_NeverChangesTheIndiaControl()
    {
        var s = OpenSettings();

        s.Surface.RaiseUnitedStatesToggleRequested(true);
        s.Surface.RaiseJapanToggleRequested(true);

        Assert.True(s.Surface.LastRenderedState!.UnitedStatesChoice!.Enabled);
        Assert.True(s.Surface.LastRenderedState.JapanChoice!.Enabled);
        Assert.False(s.Surface.LastRenderedState.InChoice!.Enabled);
        Assert.Equal(InOptInGate.NotSelected, s.Surface.LastRenderedState.InChoice.Gate);
    }

    [Fact]
    public void WithoutAIndiaOffer_TheSurfaceGetsNoIndiaControl_AndTheEventIsNotEvenSubscribed()
    {
        var s = OpenSettings(offerIn: false);

        Assert.Null(s.Surface.LastRenderedState!.InChoice);
        Assert.NotNull(s.Surface.LastRenderedState.UnitedStatesChoice);
        Assert.Equal(0, s.Surface.InToggleSubscriberCount);
    }

    [Fact]
    public void AIndiaToggleWhoseSaveFails_IsAnnouncedOnce_AndNeverClaimsIndiaIsOn()
    {
        var s = OpenSettings();
        using (new FileStream(ChoiceFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            s.Surface.RaiseInToggleRequested(true);              // the choice file is locked: it cannot be stored
        }

        Assert.Equal(1, s.SaveFailed);
        Assert.Equal(0, s.Changed);
        Assert.Equal(InOptInGate.NotSelected, s.Rig.In.CurrentGate());
        Assert.Equal(0, InHits(s.Rig.In.CurrentPipeline()));
        Assert.False(s.Surface.LastRenderedState!.InChoice!.Enabled);
        Assert.NotNull(s.Surface.LastRenderedState.StatusMessage);
    }

    // ===== the tray line ===========================================================================================================

    [Fact]
    public void TheReadinessLineFollowsTheSavedRecordsAndNeverOverclaims()
    {
        var rig = Open();

        var notEnabled = InReadinessPresenter.Present(rig.Service.ReadInReadiness(false)!.Value);
        Assert.Equal(InReadinessKind.NotEnabled, notEnabled.Kind);
        Assert.Equal("India Detection: Not Enabled", notEnabled.MenuText);

        rig.Service.SetIn(true);
        var on = InReadinessPresenter.Present(rig.Service.ReadInReadiness(false)!.Value);
        Assert.Equal(InReadinessKind.EnabledConfigured, on.Kind);
        Assert.Contains("does not show that detectors are running", on.Detail);
        Assert.Contains("India detection only", on.Detail);

        rig.Service.SetIn(false);
        Assert.Equal(InReadinessKind.DisabledByUser, InReadinessPresenter.Present(rig.Service.ReadInReadiness(false)!.Value).Kind);

        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);
        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));
        var unverified = InReadinessPresenter.Present(restarted.Service.ReadInReadiness(false)!.Value);
        Assert.Equal(InReadinessKind.ActivationUnverified, unverified.Kind);
        Assert.Contains("not a choice you made", unverified.Detail);

        Assert.Equal(InReadinessKind.Unknown, InReadinessPresenter.Present(new InReadinessSnapshot(InOptInGate.OptedIn, CountryChoiceState.On, null, false)).Kind);
        Assert.Equal(InReadinessKind.Unknown, InReadinessPresenter.Present(new InReadinessSnapshot(InOptInGate.NotSelected, CountryChoiceState.Missing, null, true)).Kind);
        Assert.Equal(InReadinessKind.Unknown, InReadinessPresenter.Unknown().Kind);
    }

    // ===== the real processor: what actually replaces the text ====================================================================

    private static ClipboardPrivacyProcessingOutcome Process(Rig rig, string text) =>
        new ClipboardPrivacyProcessor(() => rig.In.CurrentPipeline(), new FakeTrustExceptionProvider())
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 5, HasReliableSequence: true, Text: text));

    [Fact]
    public void TheRewrittenTextCarriesOnlyAsciiStemsAndNoRawIndiaValue()
    {
        var rig = Open();
        rig.Service.SetIn(true);

        var outcome = Process(rig, InText);

        var plan = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan);
        string replaced = plan.ReplacementText;
        foreach (var raw in new[] { "2341 2341 2346", "ABCPD1234E", "98765 43210", "rahul@okaxis", "Ramesh Kumar" })
        {
            Assert.DoesNotContain(raw, replaced, StringComparison.Ordinal);
        }

        Assert.Contains("[AADHAAR1]", replaced);
        Assert.Contains("[PAN1]", replaced);
        Assert.Contains("[UPI-ID1]", replaced);
    }

    [Fact]
    public void WithIndiaOff_TheSameTextIsNotRewrittenForIndiaValues_AndKoreanStillIs()
    {
        var rig = Open();

        var outcome = Process(rig, "Aadhaar: 2341 2341 2346 " + Korean);
        string replaced = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan).ReplacementText;

        Assert.Contains("2341 2341 2346", replaced, StringComparison.Ordinal);                  // the India pack was never turned on
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);            // Korean protection is unchanged
    }

    [Fact]
    public void APinAlone_IsOnlyAQuestion_NothingIsRewrittenBeforeTheDecision()
    {
        var rig = Open();
        rig.Service.SetIn(true);

        var outcome = Process(rig, "Pincode: 560001");

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
    }
}
