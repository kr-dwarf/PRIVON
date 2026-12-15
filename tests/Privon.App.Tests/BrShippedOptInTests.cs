using Privon.App;
using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.3, BR-WP01). The shipped Brazil opt-in: until the user has explicitly activated Brazil detection the product serves exactly what it
// served before, and no Brazil detector exists; an intact activation hands the decision to the same per-country choice contract the other packs follow; an activation
// that cannot be verified keeps Brazil off and says so. The packs are independent in the store, in the pipeline and on the screen.
//
// Real: the store (real files, real key), the four gated owners, the CountryChoiceService, the SettingsCoordinator, the real DetectionPipeline and the real
// ClipboardPrivacyProcessor. Simulated: the user. No real composition (see BrCompositionTests, isolated QA account only).
public sealed class BrShippedOptInTests : IDisposable
{
    private const string BrText =
        "Nome completo: Maria da Silva\nCPF: 111.444.777-35\nCNPJ: 12.ABC.345/01DE-35\nCelular: (11) 91234-5678\nRua das Flores, 123, CEP 01310-100";
    private const string UkText = "National Insurance number: AB 12 34 56 C\nTel: 020 7946 0123";
    private const string JapanText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 090-1234-5678";
    private const string UsText = "SSN: 321-54-9876";
    private const string Korean = "연락처 010-1234-5678 이메일 user@example.test 901231-1234567 카드 4111 1111 1111 1111 서버 192.168.10.20";

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "BrShippedOptIn", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string ActivationFile => Path.Combine(_root, "country-activation.bin");

    private string ChoiceFile => Path.Combine(_root, "country-settings.bin");

    private sealed class Rig(PrivonLocalStore store, UsGatedOptInOwner us, JpGatedOptInOwner jp, UkGatedOptInOwner uk, BrGatedOptInOwner br, CountryChoiceService service)
    {
        public PrivonLocalStore Store { get; } = store;
        public UsGatedOptInOwner Us { get; } = us;
        public JpGatedOptInOwner Jp { get; } = jp;
        public UkGatedOptInOwner Uk { get; } = uk;
        public BrGatedOptInOwner Br { get; } = br;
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
        return new Rig(store, us, jp, uk, br, CountryChoiceService.ForShippedOptIn(store, () => us.AuthorityUsable, offerJapan: true, offerUk: true, offerBr: true));
    }

    private static int UkHits(DetectionPipeline p, string text = UkText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));

    private static int BrHits(DetectionPipeline p, string text = BrText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("br.", StringComparison.Ordinal));

    private static int JpHits(DetectionPipeline p, string text = JapanText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));

    private static int UsHits(DetectionPipeline p, string text = UsText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("us.", StringComparison.Ordinal));

    private static string Key(DetectionCandidate c) => $"{c.PiiType}|{c.Span}|{c.Canonical?.Value}|{c.RiskLevel}";

    private static List<string> Keys(DetectionPipeline p, string text) => p.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();

    private static BrChoiceView View(Rig rig) => rig.Service.ViewBr(rig.Store.IsMasterKeyUnavailable)!;

    // ===== not selected =========================================================================================================

    [Fact]
    public void NotSelected_NoBrazilDetectorRuns_NothingIsWritten_AndThePipelineIsTheUkOwnersOwn()
    {
        var rig = Open();

        Assert.Equal(BrOptInGate.NotSelected, rig.Br.CurrentGate());
        Assert.Same(rig.Uk.CurrentPipeline(), rig.Br.CurrentPipeline());
        Assert.Equal(0, BrHits(rig.Br.CurrentPipeline()));
        Assert.False(File.Exists(ActivationFile));
        Assert.False(File.Exists(ChoiceFile));
    }

    [Fact]
    public void NotSelected_EveryOtherText_IsExactlyTheShippedDefault()
    {
        var rig = Open();
        var shipped = DetectionPipeline.CreateDefault();

        foreach (var text in new[] { Korean, JapanText, UsText, UkText, BrText })
        {
            Assert.Equal(Keys(shipped, text), Keys(rig.Br.CurrentPipeline(), text));
        }
    }

    [Fact]
    public void NotSelected_TheControlIsUncheckedNotSelectedAndEditable()
    {
        var rig = Open();
        Assert.True(rig.Service.BrOffered);

        var view = View(rig);
        Assert.False(view.Enabled);
        Assert.Equal(BrOptInGate.NotSelected, view.Gate);
        Assert.True(view.Editable);
    }

    [Fact]
    public void AStoredOnChoiceWithoutAnActivation_IsNotAnActivation()
    {
        PrivonLocalStore.OpenOrCreate(_root).SaveCountryChoice("Brazil", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        var rig = Open();

        Assert.Equal(BrOptInGate.NotSelected, rig.Br.CurrentGate());
        Assert.Equal(0, BrHits(rig.Br.CurrentPipeline()));
        Assert.False(View(rig).Enabled);
    }

    // ===== turning it on / off through the service ==============================================================================

    [Fact]
    public void TurningBrazilOn_RecordsChoiceThenActivation_AndTheVeryNextScanRunsBrazil()
    {
        var rig = Open();

        var read = rig.Service.SetBr(true);

        Assert.Equal(CountryChoiceState.On, read.State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Brazil").State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryActivation("Brazil").State);
        Assert.Equal(BrOptInGate.OptedIn, rig.Br.CurrentGate());
        Assert.True(BrHits(rig.Br.CurrentPipeline()) >= 4);

        var view = View(rig);
        Assert.True(view.Enabled);
        Assert.Equal(BrOptInGate.OptedIn, view.Gate);
    }

    [Fact]
    public void TurningBrazilOn_DoesNotTouchTheOtherCountriesRecords_NorTurnOnTheirDetection()
    {
        var rig = Open();

        rig.Service.SetBr(true);

        foreach (var country in new[] { "UnitedStates", "Japan", "UnitedKingdom" })
        {
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice(country).State);
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation(country).State);
        }

        Assert.Equal(UsOptInGate.NotSelected, rig.Us.CurrentGate());
        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Equal(UkOptInGate.NotSelected, rig.Uk.CurrentGate());
        Assert.Equal(0, UkHits(rig.Br.CurrentPipeline()));
        Assert.Equal(0, UsHits(rig.Br.CurrentPipeline()));
        Assert.Equal(0, JpHits(rig.Br.CurrentPipeline()));
        Assert.False(rig.Service.ViewUnitedStates(rig.Store.IsMasterKeyUnavailable).Enabled);
        Assert.False(rig.Service.ViewJapan(rig.Store.IsMasterKeyUnavailable)!.Enabled);
    }

    [Fact]
    public void TurningTheOtherPacksOn_DoesNotTouchBrazilRecords_NorTurnOnBrazilDetection()
    {
        var rig = Open();

        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);
        rig.Service.SetUk(true);

        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("Brazil").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("Brazil").State);
        Assert.Equal(BrOptInGate.NotSelected, rig.Br.CurrentGate());
        Assert.Equal(0, BrHits(rig.Br.CurrentPipeline()));
        Assert.True(UsHits(rig.Br.CurrentPipeline()) >= 1);
        Assert.True(JpHits(rig.Br.CurrentPipeline()) >= 3);
        Assert.True(UkHits(rig.Br.CurrentPipeline()) >= 2);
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
        string all = UsText + "\n" + JapanText + "\n" + UkText + "\n" + BrText;

        var p = rig.Br.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.True(UkHits(p, all) >= 2);
        Assert.True(BrHits(p, all) >= 4);

        rig.Service.SetBr(false);
        p = rig.Br.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.Equal(0, BrHits(p, all));
        Assert.Equal(BrOptInGate.OptedIn, View(rig).Gate);                  // still activated; the user turned it off
        Assert.False(View(rig).Enabled);

        rig.Service.SetBr(true);
        rig.Service.SetJapan(false);
        rig.Service.SetUnitedStates(false);
        p = rig.Br.CurrentPipeline();
        Assert.Equal(0, UsHits(p, all));
        Assert.Equal(0, JpHits(p, all));
        Assert.True(BrHits(p, all) >= 4);
    }

    [Fact]
    public void TurningBrazilOnAndOffAndOn_EndsOn_AndARepeatedRequestWritesNothingNew()
    {
        var rig = Open();
        rig.Service.SetBr(true);
        var before = File.ReadAllBytes(ChoiceFile);

        rig.Service.SetBr(true);                                            // repeated: nothing to write
        Assert.Equal(before, File.ReadAllBytes(ChoiceFile));

        rig.Service.SetBr(false);
        Assert.Equal(CountryChoiceState.Off, rig.Store.LoadCountryChoice("Brazil").State);
        rig.Service.SetBr(true);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Brazil").State);
        Assert.True(BrHits(rig.Br.CurrentPipeline()) >= 4);
    }

    // ===== the choice survives a restart; a damaged record is never read as ON ==================================================

    [Fact]
    public void TheChoiceSurvivesARestart_ANewStoreAndNewOwnersSeeTheSameState()
    {
        Open().Service.SetBr(true);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(BrOptInGate.OptedIn, restarted.Br.CurrentGate());
        Assert.True(View(restarted).Enabled);
        Assert.True(BrHits(restarted.Br.CurrentPipeline()) >= 4);
    }

    [Fact]
    public void ACorruptActivationRecord_KeepsBrazilOff_IsReportedUnverifiable_AndEveryOtherProtectionKeepsRunning()
    {
        var rig = Open();
        rig.Service.SetBr(true);
        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(BrOptInGate.Unverifiable, restarted.Br.CurrentGate());
        Assert.Equal(0, BrHits(restarted.Br.CurrentPipeline()));
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Br.CurrentPipeline(), Korean));

        var view = View(restarted);
        Assert.False(view.Enabled);
        Assert.Equal(BrOptInGate.Unverifiable, view.Gate);
        Assert.True(view.Editable);                                         // the user can enable it again, which records it anew
        restarted.Service.SetBr(true);
        Assert.Equal(BrOptInGate.OptedIn, restarted.Br.CurrentGate());
    }

    [Fact]
    public void ACorruptActivationFile_TakesEveryCountrysGateDown_ButNeverAnyKoreanOrGlobalProtection()
    {
        var rig = Open();
        rig.Service.SetBr(true);
        rig.Service.SetJapan(true);
        File.WriteAllBytes(ActivationFile, [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.NotEqual(BrOptInGate.OptedIn, restarted.Br.CurrentGate());
        Assert.NotEqual(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Br.CurrentPipeline(), Korean));
    }

    [Fact]
    public void ACorruptCountryChoiceRecord_AfterActivation_KeepsBrazilRunning_FailTowardProtection()
    {
        var rig = Open();
        rig.Service.SetBr(true);
        File.WriteAllBytes(ChoiceFile, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(BrOptInGate.OptedIn, restarted.Br.CurrentGate());
        Assert.True(BrHits(restarted.Br.CurrentPipeline()) >= 4);           // only an authenticated Off stops a pack
        Assert.True(View(restarted).Enabled);
    }

    // ===== the service refuses what is not offered ===============================================================================

    [Fact]
    public void AServiceBuiltWithoutBrazil_OffersNoControl_AndRefusesToStoreAChoice()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var service = CountryChoiceService.ForShippedOptIn(store, () => true, offerJapan: true);

        Assert.False(service.BrOffered);
        Assert.Null(service.ViewBr(false));
        Assert.Null(service.ReadBrReadiness(false));
        Assert.Throws<InvalidOperationException>(() => service.SetBr(true));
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
        var service = new CountryChoiceService(new FailingChoiceStore(), activation, () => true, offerJapan: true, offerBr: true);

        Assert.Throws<IOException>(() => service.SetBr(true));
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

    private SettingsRig OpenSettings(bool offerBr = true)
    {
        var rig = Open();
        var surface = new FakeSettingsSurface();
        var service = offerBr ? rig.Service : CountryChoiceService.ForShippedOptIn(rig.Store, () => rig.Us.AuthorityUsable, offerJapan: true);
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
    public void TheSurfaceIsToldAboutBrazil_AsUncheckedNotSelected_WhenOpened()
    {
        var s = OpenSettings();

        var shown = s.Surface.LastRenderedState!.BrChoice!;
        Assert.False(shown.Enabled);
        Assert.Equal(BrOptInGate.NotSelected, shown.Gate);
        Assert.Equal(1, s.Surface.BrToggleSubscriberCount);
    }

    [Fact]
    public void ABrazilToggleFromTheSurface_IsStored_Rendered_AndAnnounced()
    {
        var s = OpenSettings();

        s.Surface.RaiseBrToggleRequested(true);

        Assert.Equal(BrOptInGate.OptedIn, s.Rig.Br.CurrentGate());
        Assert.True(s.Surface.LastRenderedState!.BrChoice!.Enabled);
        Assert.Null(s.Surface.LastRenderedState.StatusMessage);
        Assert.Equal(1, s.Changed);
        Assert.False(s.Surface.LastRenderedState.UnitedStatesChoice!.Enabled);   // the other packs are untouched on screen too
        Assert.False(s.Surface.LastRenderedState.JapanChoice!.Enabled);

        s.Surface.RaiseBrToggleRequested(false);
        Assert.False(s.Surface.LastRenderedState!.BrChoice!.Enabled);
        Assert.Equal(2, s.Changed);
    }

    [Fact]
    public void AUsOrJapanToggle_NeverChangesTheBrazilControl()
    {
        var s = OpenSettings();

        s.Surface.RaiseUnitedStatesToggleRequested(true);
        s.Surface.RaiseJapanToggleRequested(true);

        Assert.True(s.Surface.LastRenderedState!.UnitedStatesChoice!.Enabled);
        Assert.True(s.Surface.LastRenderedState.JapanChoice!.Enabled);
        Assert.False(s.Surface.LastRenderedState.BrChoice!.Enabled);
        Assert.Equal(BrOptInGate.NotSelected, s.Surface.LastRenderedState.BrChoice.Gate);
    }

    [Fact]
    public void WithoutABrazilOffer_TheSurfaceGetsNoBrazilControl_AndTheEventIsNotEvenSubscribed()
    {
        var s = OpenSettings(offerBr: false);

        Assert.Null(s.Surface.LastRenderedState!.BrChoice);
        Assert.NotNull(s.Surface.LastRenderedState.UnitedStatesChoice);
        Assert.Equal(0, s.Surface.BrToggleSubscriberCount);
    }

    [Fact]
    public void ABrazilToggleWhoseSaveFails_IsAnnouncedOnce_AndNeverClaimsBrazilIsOn()
    {
        var s = OpenSettings();
        using (new FileStream(ChoiceFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            s.Surface.RaiseBrToggleRequested(true);              // the choice file is locked: it cannot be stored
        }

        Assert.Equal(1, s.SaveFailed);
        Assert.Equal(0, s.Changed);
        Assert.Equal(BrOptInGate.NotSelected, s.Rig.Br.CurrentGate());
        Assert.Equal(0, BrHits(s.Rig.Br.CurrentPipeline()));
        Assert.False(s.Surface.LastRenderedState!.BrChoice!.Enabled);
        Assert.NotNull(s.Surface.LastRenderedState.StatusMessage);
    }

    // ===== the tray line ===========================================================================================================

    [Fact]
    public void TheReadinessLineFollowsTheSavedRecordsAndNeverOverclaims()
    {
        var rig = Open();

        var notEnabled = BrReadinessPresenter.Present(rig.Service.ReadBrReadiness(false)!.Value);
        Assert.Equal(BrReadinessKind.NotEnabled, notEnabled.Kind);
        Assert.Equal("Brazil Detection: Not Enabled", notEnabled.MenuText);

        rig.Service.SetBr(true);
        var on = BrReadinessPresenter.Present(rig.Service.ReadBrReadiness(false)!.Value);
        Assert.Equal(BrReadinessKind.EnabledConfigured, on.Kind);
        Assert.Contains("does not show that detectors are running", on.Detail);
        Assert.Contains("Brazil detection only", on.Detail);

        rig.Service.SetBr(false);
        Assert.Equal(BrReadinessKind.DisabledByUser, BrReadinessPresenter.Present(rig.Service.ReadBrReadiness(false)!.Value).Kind);

        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);
        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));
        var unverified = BrReadinessPresenter.Present(restarted.Service.ReadBrReadiness(false)!.Value);
        Assert.Equal(BrReadinessKind.ActivationUnverified, unverified.Kind);
        Assert.Contains("not a choice you made", unverified.Detail);

        Assert.Equal(BrReadinessKind.Unknown, BrReadinessPresenter.Present(new BrReadinessSnapshot(BrOptInGate.OptedIn, CountryChoiceState.On, null, false)).Kind);
        Assert.Equal(BrReadinessKind.Unknown, BrReadinessPresenter.Present(new BrReadinessSnapshot(BrOptInGate.NotSelected, CountryChoiceState.Missing, null, true)).Kind);
        Assert.Equal(BrReadinessKind.Unknown, BrReadinessPresenter.Unknown().Kind);
    }

    // ===== the real processor: what actually replaces the text ====================================================================

    private static ClipboardPrivacyProcessingOutcome Process(Rig rig, string text) =>
        new ClipboardPrivacyProcessor(() => rig.Br.CurrentPipeline(), new FakeTrustExceptionProvider())
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 5, HasReliableSequence: true, Text: text));

    [Fact]
    public void TheRewrittenTextCarriesOnlyAsciiStemsAndNoRawBrazilValue()
    {
        var rig = Open();
        rig.Service.SetBr(true);

        var outcome = Process(rig, BrText);

        var plan = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan);
        string replaced = plan.ReplacementText;
        foreach (var raw in new[] { "111.444.777-35", "12.ABC.345/01DE-35", "91234-5678", "Rua das Flores", "Maria da Silva" })
        {
            Assert.DoesNotContain(raw, replaced, StringComparison.Ordinal);
        }

        Assert.Contains("[CPF1]", replaced);
        Assert.Contains("[CNPJ1]", replaced);
    }

    [Fact]
    public void WithBrazilOff_TheSameTextIsNotRewrittenForBrazilValues_AndKoreanStillIs()
    {
        var rig = Open();

        var outcome = Process(rig, "CPF: 111.444.777-35 " + Korean);
        string replaced = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan).ReplacementText;

        Assert.Contains("111.444.777-35", replaced, StringComparison.Ordinal);                  // the Brazil pack was never turned on
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);            // Korean protection is unchanged
    }

    [Fact]
    public void ACepAlone_IsOnlyAQuestion_NothingIsRewrittenBeforeTheDecision()
    {
        var rig = Open();
        rig.Service.SetBr(true);

        var outcome = Process(rig, "CEP: 01310-100");

        Assert.Null(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);
    }
}
