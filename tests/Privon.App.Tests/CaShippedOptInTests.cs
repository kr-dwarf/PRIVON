using Privon.App;
using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.InProductIntegration;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.5, CA-WP01). The shipped Canada opt-in: until the user has explicitly activated Canada detection the product serves exactly what it
// served before, and no Canada detector exists; an intact activation hands the decision to the same per-country choice contract the other packs follow; an activation
// that cannot be verified keeps Canada off and says so. The packs are independent in the store, in the pipeline and on the screen.
//
// Real: the store (real files, real key), the four gated owners, the CountryChoiceService, the SettingsCoordinator, the real DetectionPipeline and the real
// ClipboardPrivacyProcessor. Simulated: the user. No real composition (see InCompositionTests, isolated QA account only).
public sealed class CaShippedOptInTests : IDisposable
{
    private const string CaText =
        "Full name: Marie Tremblay\nSIN: 123 456 782\nTel: +1 416 555 0199\nPassport: AB123456\n123 Main St, Toronto ON M5V 2T6";
    private const string InText = "Aadhaar: 2341 2341 2346\nPAN: ABCPD1234E\nMobile: +91 98765 43210";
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

    private sealed class Rig(PrivonLocalStore store, UsGatedOptInOwner us, JpGatedOptInOwner jp, UkGatedOptInOwner uk, BrGatedOptInOwner br, InGatedOptInOwner india, CaGatedOptInOwner canada, CountryChoiceService service)
    {
        public PrivonLocalStore Store { get; } = store;
        public UsGatedOptInOwner Us { get; } = us;
        public JpGatedOptInOwner Jp { get; } = jp;
        public UkGatedOptInOwner Uk { get; } = uk;
        public BrGatedOptInOwner Br { get; } = br;
        public InGatedOptInOwner In { get; } = india;
        public CaGatedOptInOwner Ca { get; } = canada;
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
        var canada = CaGatedOptInOwner.CreateProduction(store, us, jp, uk, br, india);
        _disposables.Add(canada);
        return new Rig(store, us, jp, uk, br, india, canada, CountryChoiceService.ForShippedOptIn(store, () => us.AuthorityUsable, offerJapan: true, offerUk: true, offerBr: true, offerIn: true, offerCa: true));
    }

    private static int BrHits(DetectionPipeline p, string text = BrText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("br.", StringComparison.Ordinal));

    private static int UkHits(DetectionPipeline p, string text = UkText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));

    private static int CaHits(DetectionPipeline p, string text = CaText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("ca.", StringComparison.Ordinal));

    private static int InHits(DetectionPipeline p, string text = InText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("in.", StringComparison.Ordinal));

    private static int JpHits(DetectionPipeline p, string text = JapanText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));

    private static int UsHits(DetectionPipeline p, string text = UsText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("us.", StringComparison.Ordinal));

    private static string Key(DetectionCandidate c) => $"{c.PiiType}|{c.Span}|{c.Canonical?.Value}|{c.RiskLevel}";

    private static List<string> Keys(DetectionPipeline p, string text) => p.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();

    private static CaChoiceView View(Rig rig) => rig.Service.ViewCa(rig.Store.IsMasterKeyUnavailable)!;

    // ===== not selected =========================================================================================================

    [Fact]
    public void NotSelected_NoCanadaDetectorRuns_NothingIsWritten_AndThePipelineIsTheIndiaOwnersOwn()
    {
        var rig = Open();

        Assert.Equal(CaOptInGate.NotSelected, rig.Ca.CurrentGate());
        Assert.Same(rig.In.CurrentPipeline(), rig.Ca.CurrentPipeline());
        Assert.Equal(0, CaHits(rig.Ca.CurrentPipeline()));
        Assert.False(File.Exists(ActivationFile));
        Assert.False(File.Exists(ChoiceFile));
    }

    [Fact]
    public void NotSelected_EveryOtherText_IsExactlyTheShippedDefault()
    {
        var rig = Open();
        var shipped = DetectionPipeline.CreateDefault();

        foreach (var text in new[] { Korean, JapanText, UsText, UkText, InText, CaText })
        {
            Assert.Equal(Keys(shipped, text), Keys(rig.Ca.CurrentPipeline(), text));
        }
    }

    [Fact]
    public void NotSelected_TheControlIsUncheckedNotSelectedAndEditable()
    {
        var rig = Open();
        Assert.True(rig.Service.CaOffered);

        var view = View(rig);
        Assert.False(view.Enabled);
        Assert.Equal(CaOptInGate.NotSelected, view.Gate);
        Assert.True(view.Editable);
    }

    [Fact]
    public void AStoredOnChoiceWithoutAnActivation_IsNotAnActivation()
    {
        PrivonLocalStore.OpenOrCreate(_root).SaveCountryChoice("Canada", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        var rig = Open();

        Assert.Equal(CaOptInGate.NotSelected, rig.Ca.CurrentGate());
        Assert.Equal(0, CaHits(rig.Ca.CurrentPipeline()));
        Assert.False(View(rig).Enabled);
    }

    // ===== turning it on / off through the service ==============================================================================

    [Fact]
    public void TurningCanadaOn_RecordsChoiceThenActivation_AndTheVeryNextScanRunsCanada()
    {
        var rig = Open();

        var read = rig.Service.SetCa(true);

        Assert.Equal(CountryChoiceState.On, read.State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Canada").State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryActivation("Canada").State);
        Assert.Equal(CaOptInGate.OptedIn, rig.Ca.CurrentGate());
        Assert.True(CaHits(rig.Ca.CurrentPipeline()) >= 4);

        var view = View(rig);
        Assert.True(view.Enabled);
        Assert.Equal(CaOptInGate.OptedIn, view.Gate);
    }

    [Fact]
    public void TurningCanadaOn_DoesNotTouchTheOtherCountriesRecords_NorTurnOnTheirDetection()
    {
        var rig = Open();

        rig.Service.SetCa(true);

        foreach (var country in new[] { "UnitedStates", "Japan", "UnitedKingdom", "Brazil", "India" })
        {
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice(country).State);
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation(country).State);
        }

        Assert.Equal(UsOptInGate.NotSelected, rig.Us.CurrentGate());
        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Equal(UkOptInGate.NotSelected, rig.Uk.CurrentGate());
        Assert.Equal(BrOptInGate.NotSelected, rig.Br.CurrentGate());
        Assert.Equal(InOptInGate.NotSelected, rig.In.CurrentGate());
        Assert.Equal(0, BrHits(rig.Ca.CurrentPipeline()));
        Assert.Equal(0, InHits(rig.Ca.CurrentPipeline()));
        Assert.Equal(0, UkHits(rig.Ca.CurrentPipeline()));
        Assert.Equal(0, UsHits(rig.Ca.CurrentPipeline()));
        Assert.Equal(0, JpHits(rig.Ca.CurrentPipeline()));
        Assert.False(rig.Service.ViewUnitedStates(rig.Store.IsMasterKeyUnavailable).Enabled);
        Assert.False(rig.Service.ViewJapan(rig.Store.IsMasterKeyUnavailable)!.Enabled);
    }

    [Fact]
    public void TurningTheOtherPacksOn_DoesNotTouchCanadaRecords_NorTurnOnCanadaDetection()
    {
        var rig = Open();

        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);
        rig.Service.SetUk(true);
        rig.Service.SetBr(true);
        rig.Service.SetIn(true);

        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("Canada").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("Canada").State);
        Assert.Equal(CaOptInGate.NotSelected, rig.Ca.CurrentGate());
        Assert.Equal(0, CaHits(rig.Ca.CurrentPipeline()));
        Assert.True(BrHits(rig.Ca.CurrentPipeline()) >= 1);
        Assert.True(UsHits(rig.Ca.CurrentPipeline()) >= 1);
        Assert.True(JpHits(rig.Ca.CurrentPipeline()) >= 3);
        Assert.True(UkHits(rig.Ca.CurrentPipeline()) >= 2);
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
        rig.Service.SetCa(true);
        string all = UsText + "\n" + JapanText + "\n" + UkText + "\n" + BrText + "\n" + InText + "\n" + CaText;

        var p = rig.Ca.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.True(UkHits(p, all) >= 2);
        Assert.True(BrHits(p, all) >= 2);
        Assert.True(CaHits(p, all) >= 2);      // the SIN and the phone are Canada's own; a name or a passport label another pack also reads is kept once, by the lower rank

        rig.Service.SetCa(false);
        p = rig.Ca.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.Equal(0, CaHits(p, all));
        Assert.Equal(CaOptInGate.OptedIn, View(rig).Gate);                  // still activated; the user turned it off
        Assert.False(View(rig).Enabled);

        rig.Service.SetCa(true);
        rig.Service.SetJapan(false);
        rig.Service.SetUnitedStates(false);
        p = rig.Ca.CurrentPipeline();
        Assert.Equal(0, UsHits(p, all));
        Assert.Equal(0, JpHits(p, all));
        Assert.True(CaHits(p, all) >= 2);      // the SIN and the phone are Canada's own; a name or a passport label another pack also reads is kept once, by the lower rank
    }

    [Fact]
    public void TurningCanadaOnAndOffAndOn_EndsOn_AndARepeatedRequestWritesNothingNew()
    {
        var rig = Open();
        rig.Service.SetCa(true);
        var before = File.ReadAllBytes(ChoiceFile);

        rig.Service.SetCa(true);                                            // repeated: nothing to write
        Assert.Equal(before, File.ReadAllBytes(ChoiceFile));

        rig.Service.SetCa(false);
        Assert.Equal(CountryChoiceState.Off, rig.Store.LoadCountryChoice("Canada").State);
        rig.Service.SetCa(true);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Canada").State);
        Assert.True(CaHits(rig.Ca.CurrentPipeline()) >= 4);
    }

    // ===== the choice survives a restart; a damaged record is never read as ON ==================================================

    [Fact]
    public void TheChoiceSurvivesARestart_ANewStoreAndNewOwnersSeeTheSameState()
    {
        Open().Service.SetCa(true);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(CaOptInGate.OptedIn, restarted.Ca.CurrentGate());
        Assert.True(View(restarted).Enabled);
        Assert.True(CaHits(restarted.Ca.CurrentPipeline()) >= 4);
    }

    [Fact]
    public void ACorruptActivationRecord_KeepsCanadaOff_IsReportedUnverifiable_AndEveryOtherProtectionKeepsRunning()
    {
        var rig = Open();
        rig.Service.SetCa(true);
        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(CaOptInGate.Unverifiable, restarted.Ca.CurrentGate());
        Assert.Equal(0, CaHits(restarted.Ca.CurrentPipeline()));
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Ca.CurrentPipeline(), Korean));

        var view = View(restarted);
        Assert.False(view.Enabled);
        Assert.Equal(CaOptInGate.Unverifiable, view.Gate);
        Assert.True(view.Editable);                                         // the user can enable it again, which records it anew
        restarted.Service.SetCa(true);
        Assert.Equal(CaOptInGate.OptedIn, restarted.Ca.CurrentGate());
    }

    [Fact]
    public void ACorruptActivationFile_TakesEveryCountrysGateDown_ButNeverAnyKoreanOrGlobalProtection()
    {
        var rig = Open();
        rig.Service.SetCa(true);
        rig.Service.SetJapan(true);
        File.WriteAllBytes(ActivationFile, [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.NotEqual(CaOptInGate.OptedIn, restarted.Ca.CurrentGate());
        Assert.NotEqual(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Ca.CurrentPipeline(), Korean));
    }

    [Fact]
    public void ACorruptCountryChoiceRecord_AfterActivation_KeepsCanadaRunning_FailTowardProtection()
    {
        var rig = Open();
        rig.Service.SetCa(true);
        File.WriteAllBytes(ChoiceFile, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(CaOptInGate.OptedIn, restarted.Ca.CurrentGate());
        Assert.True(CaHits(restarted.Ca.CurrentPipeline()) >= 4);           // only an authenticated Off stops a pack
        Assert.True(View(restarted).Enabled);
    }

    // ===== the service refuses what is not offered ===============================================================================

    [Fact]
    public void AServiceBuiltWithoutCanada_OffersNoControl_AndRefusesToStoreAChoice()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var service = CountryChoiceService.ForShippedOptIn(store, () => true, offerJapan: true);

        Assert.False(service.CaOffered);
        Assert.Null(service.ViewCa(false));
        Assert.Null(service.ReadCaReadiness(false));
        Assert.Throws<InvalidOperationException>(() => service.SetCa(true));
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
        var service = new CountryChoiceService(new FailingChoiceStore(), activation, () => true, offerJapan: true, offerIn: true, offerCa: true);

        Assert.Throws<IOException>(() => service.SetCa(true));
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

    private SettingsRig OpenSettings(bool offerCa = true)
    {
        var rig = Open();
        var surface = new FakeSettingsSurface();
        var service = offerCa ? rig.Service : CountryChoiceService.ForShippedOptIn(rig.Store, () => rig.Us.AuthorityUsable, offerJapan: true);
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
    public void TheSurfaceIsToldAboutCanada_AsUncheckedNotSelected_WhenOpened()
    {
        var s = OpenSettings();

        var shown = s.Surface.LastRenderedState!.CaChoice!;
        Assert.False(shown.Enabled);
        Assert.Equal(CaOptInGate.NotSelected, shown.Gate);
        Assert.Equal(1, s.Surface.CaToggleSubscriberCount);
    }

    [Fact]
    public void ACanadaToggleFromTheSurface_IsStored_Rendered_AndAnnounced()
    {
        var s = OpenSettings();

        s.Surface.RaiseCaToggleRequested(true);

        Assert.Equal(CaOptInGate.OptedIn, s.Rig.Ca.CurrentGate());
        Assert.True(s.Surface.LastRenderedState!.CaChoice!.Enabled);
        Assert.Null(s.Surface.LastRenderedState.StatusMessage);
        Assert.Equal(1, s.Changed);
        Assert.False(s.Surface.LastRenderedState.UnitedStatesChoice!.Enabled);   // the other packs are untouched on screen too
        Assert.False(s.Surface.LastRenderedState.JapanChoice!.Enabled);

        s.Surface.RaiseCaToggleRequested(false);
        Assert.False(s.Surface.LastRenderedState!.CaChoice!.Enabled);
        Assert.Equal(2, s.Changed);
    }

    [Fact]
    public void AUsOrJapanToggle_NeverChangesTheCanadaControl()
    {
        var s = OpenSettings();

        s.Surface.RaiseUnitedStatesToggleRequested(true);
        s.Surface.RaiseJapanToggleRequested(true);

        Assert.True(s.Surface.LastRenderedState!.UnitedStatesChoice!.Enabled);
        Assert.True(s.Surface.LastRenderedState.JapanChoice!.Enabled);
        Assert.False(s.Surface.LastRenderedState.CaChoice!.Enabled);
        Assert.Equal(CaOptInGate.NotSelected, s.Surface.LastRenderedState.CaChoice.Gate);
    }

    [Fact]
    public void WithoutACanadaOffer_TheSurfaceGetsNoCanadaControl_AndTheEventIsNotEvenSubscribed()
    {
        var s = OpenSettings(offerCa: false);

        Assert.Null(s.Surface.LastRenderedState!.CaChoice);
        Assert.NotNull(s.Surface.LastRenderedState.UnitedStatesChoice);
        Assert.Equal(0, s.Surface.CaToggleSubscriberCount);
    }

    [Fact]
    public void ACanadaToggleWhoseSaveFails_IsAnnouncedOnce_AndNeverClaimsCanadaIsOn()
    {
        var s = OpenSettings();
        using (new FileStream(ChoiceFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            s.Surface.RaiseCaToggleRequested(true);              // the choice file is locked: it cannot be stored
        }

        Assert.Equal(1, s.SaveFailed);
        Assert.Equal(0, s.Changed);
        Assert.Equal(CaOptInGate.NotSelected, s.Rig.Ca.CurrentGate());
        Assert.Equal(0, CaHits(s.Rig.Ca.CurrentPipeline()));
        Assert.False(s.Surface.LastRenderedState!.CaChoice!.Enabled);
        Assert.NotNull(s.Surface.LastRenderedState.StatusMessage);
    }

    // ===== the tray line ===========================================================================================================

    [Fact]
    public void TheReadinessLineFollowsTheSavedRecordsAndNeverOverclaims()
    {
        var rig = Open();

        var notEnabled = CaReadinessPresenter.Present(rig.Service.ReadCaReadiness(false)!.Value);
        Assert.Equal(CaReadinessKind.NotEnabled, notEnabled.Kind);
        Assert.Equal("Canada Detection: Not Enabled", notEnabled.MenuText);

        rig.Service.SetCa(true);
        var on = CaReadinessPresenter.Present(rig.Service.ReadCaReadiness(false)!.Value);
        Assert.Equal(CaReadinessKind.EnabledConfigured, on.Kind);
        Assert.Contains("does not show that detectors are running", on.Detail);
        Assert.Contains("Canada detection only", on.Detail);

        rig.Service.SetCa(false);
        Assert.Equal(CaReadinessKind.DisabledByUser, CaReadinessPresenter.Present(rig.Service.ReadCaReadiness(false)!.Value).Kind);

        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);
        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));
        var unverified = CaReadinessPresenter.Present(restarted.Service.ReadCaReadiness(false)!.Value);
        Assert.Equal(CaReadinessKind.ActivationUnverified, unverified.Kind);
        Assert.Contains("not a choice you made", unverified.Detail);

        Assert.Equal(CaReadinessKind.Unknown, CaReadinessPresenter.Present(new CaReadinessSnapshot(CaOptInGate.OptedIn, CountryChoiceState.On, null, false)).Kind);
        Assert.Equal(CaReadinessKind.Unknown, CaReadinessPresenter.Present(new CaReadinessSnapshot(CaOptInGate.NotSelected, CountryChoiceState.Missing, null, true)).Kind);
        Assert.Equal(CaReadinessKind.Unknown, CaReadinessPresenter.Unknown().Kind);
    }

    // ===== the real processor: what actually replaces the text ====================================================================

    private static ClipboardPrivacyProcessingOutcome Process(Rig rig, string text) =>
        new ClipboardPrivacyProcessor(() => rig.Ca.CurrentPipeline(), new FakeTrustExceptionProvider())
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 5, HasReliableSequence: true, Text: text));

    [Fact]
    public void TheRewrittenTextCarriesTheCanadaStemsAndNoRawCanadaValue()
    {
        var rig = Open();
        rig.Service.SetCa(true);

        var outcome = Process(rig, CaText);

        var plan = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan);
        string replaced = plan.ReplacementText;
        foreach (var raw in new[] { "123 456 782", "AB123456", "416 555 0199", "Marie Tremblay", "M5V 2T6", "123 Main St" })
        {
            Assert.DoesNotContain(raw, replaced, StringComparison.Ordinal);
        }

        Assert.Contains("[SIN1]", replaced);
        Assert.Contains("[CA-PASSPORT1]", replaced);
    }

    [Fact]
    public void WithCanadaOff_TheSameTextIsNotRewrittenForCanadaValues_AndKoreanStillIs()
    {
        var rig = Open();

        var outcome = Process(rig, "SIN: 123 456 782 " + Korean);
        string replaced = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan).ReplacementText;

        Assert.Contains("123 456 782", replaced, StringComparison.Ordinal);                     // the Canada pack was never turned on
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);            // Korean protection is unchanged
    }

    [Fact]
    public void APostalCodeAlone_IsOnlyAQuestion_NothingIsRewrittenBeforeTheDecision()
    {
        var rig = Open();
        rig.Service.SetCa(true);

        var outcome = Process(rig, "Postal code: M5V 2T6");

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
    }

    [Fact]
    public void AnUnlabelledGroupedSin_IsOnlyAQuestion_AndALabelledOneIsRewrittenAtOnce()
    {
        var rig = Open();
        rig.Service.SetCa(true);

        var question = Process(rig, "ref 123 456 782 end");
        Assert.Null(question.WritePlan);
        Assert.NotNull(question.DecisionPlan);

        var protectedAtOnce = Process(rig, "SIN: 123 456 782 and ref 987 654 321");
        string replaced = Assert.IsType<ClipboardWritePlan>(protectedAtOnce.WritePlan).ReplacementText;
        Assert.DoesNotContain("123 456 782", replaced, StringComparison.Ordinal);
    }

    [Fact]
    public void TheCanadaPackIsIndependentOfTheIndiaPack_InTheStoreAndOnTheScreen()
    {
        var rig = Open();
        rig.Service.SetIn(true);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("Canada").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("Canada").State);
        Assert.Equal(CaOptInGate.NotSelected, rig.Ca.CurrentGate());
        Assert.Equal(0, CaHits(rig.Ca.CurrentPipeline()));
        Assert.True(InHits(rig.Ca.CurrentPipeline()) >= 2);

        rig.Service.SetCa(true);
        rig.Service.SetIn(false);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Canada").State);
        Assert.Equal(CountryChoiceState.Off, rig.Store.LoadCountryChoice("India").State);
        Assert.True(CaHits(rig.Ca.CurrentPipeline()) >= 4);
        Assert.Equal(0, InHits(rig.Ca.CurrentPipeline()));
    }
}
