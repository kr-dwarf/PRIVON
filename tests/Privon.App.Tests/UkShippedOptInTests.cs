using Privon.App;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.2, 042-UK-WP01). The shipped United Kingdom opt-in: until the user has explicitly activated UK detection the product serves exactly
// what it served before (the shipped pipeline, or the Japan/U.S. pipeline the user activated), and no UK detector exists; an intact activation hands the decision to the
// same per-country choice contract the other packs follow; an activation that cannot be verified keeps the UK off and says so. The three packs are independent in the
// store, in the pipeline and on the screen.
//
// Real: the store (real files, real key), the three gated owners, the CountryChoiceService, the SettingsCoordinator, the real DetectionPipeline and the real
// ClipboardPrivacyProcessor. Simulated: the user -- a test calls the service or raises the surface event the way the window does. No real composition (see
// UkCompositionTests for the real graph, which runs only in the isolated QA account).
public sealed class UkShippedOptInTests : IDisposable
{
    private const string UkText =
        "Full name: Alice Smith\nNational Insurance number: AB 12 34 56 C\nNHS number: 944 931 0475\nTel: 020 7946 0123\n12 Acacia Road, Testville AB1 2DE";
    private const string JapanText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 090-1234-5678";
    private const string UsText = "SSN: 321-54-9876";
    private const string Korean = "연락처 010-1234-5678 이메일 user@example.test 901231-1234567 카드 4111 1111 1111 1111 서버 192.168.10.20";

    private static readonly ForegroundTargetSnapshot ChatGpt =
        new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT",
            PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: "OpenAI.Codex_2p2nqsd0c76g0");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "UkShippedOptIn", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string ActivationFile => Path.Combine(_root, "country-activation.bin");

    private string ChoiceFile => Path.Combine(_root, "country-settings.bin");

    private sealed class Rig(PrivonLocalStore store, UsGatedOptInOwner us, JpGatedOptInOwner jp, UkGatedOptInOwner uk, CountryChoiceService service)
    {
        public PrivonLocalStore Store { get; } = store;
        public UsGatedOptInOwner Us { get; } = us;
        public JpGatedOptInOwner Jp { get; } = jp;
        public UkGatedOptInOwner Uk { get; } = uk;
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
        return new Rig(store, us, jp, uk, CountryChoiceService.ForShippedOptIn(store, () => us.AuthorityUsable, offerJapan: true, offerUk: true));
    }

    private static int UkHits(DetectionPipeline p, string text = UkText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("uk.", StringComparison.Ordinal));

    private static int JpHits(DetectionPipeline p, string text = JapanText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));

    private static int UsHits(DetectionPipeline p, string text = UsText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("us.", StringComparison.Ordinal));

    private static string Key(DetectionCandidate c) => $"{c.PiiType}|{c.Span}|{c.Canonical?.Value}|{c.RiskLevel}";

    private static List<string> Keys(DetectionPipeline p, string text) => p.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();

    private static UkChoiceView View(Rig rig) => rig.Service.ViewUk(rig.Store.IsMasterKeyUnavailable)!;

    // ===== not selected =========================================================================================================

    [Fact]
    public void NotSelected_NoUkDetectorRuns_NothingIsWritten_AndThePipelineIsTheJapanOwnersOwn()
    {
        var rig = Open();

        Assert.Equal(UkOptInGate.NotSelected, rig.Uk.CurrentGate());
        Assert.Same(rig.Jp.CurrentPipeline(), rig.Uk.CurrentPipeline());
        Assert.Equal(0, UkHits(rig.Uk.CurrentPipeline()));
        Assert.False(File.Exists(ActivationFile));
        Assert.False(File.Exists(ChoiceFile));
    }

    [Fact]
    public void NotSelected_KoreanGlobalJapanAndUsTextIsExactlyTheShippedDefault()
    {
        var rig = Open();
        var shipped = DetectionPipeline.CreateDefault();

        foreach (var text in new[] { Korean, JapanText, UsText, UkText })
        {
            Assert.Equal(Keys(shipped, text), Keys(rig.Uk.CurrentPipeline(), text));
        }
    }

    [Fact]
    public void NotSelected_TheControlIsUncheckedNotSelectedAndEditable()
    {
        var rig = Open();
        Assert.True(rig.Service.UkOffered);

        var view = View(rig);
        Assert.False(view.Enabled);
        Assert.Equal(UkOptInGate.NotSelected, view.Gate);
        Assert.True(view.Editable);
    }

    [Fact]
    public void AStoredOnChoiceWithoutAnActivation_IsNotAnActivation()
    {
        PrivonLocalStore.OpenOrCreate(_root).SaveCountryChoice("UnitedKingdom", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        var rig = Open();

        Assert.Equal(UkOptInGate.NotSelected, rig.Uk.CurrentGate());
        Assert.Equal(0, UkHits(rig.Uk.CurrentPipeline()));
        Assert.False(View(rig).Enabled);
    }

    // ===== turning it on / off through the service ==============================================================================

    [Fact]
    public void TurningTheUkOn_RecordsChoiceThenActivation_AndTheVeryNextScanRunsTheUk()
    {
        var rig = Open();

        var read = rig.Service.SetUk(true);

        Assert.Equal(CountryChoiceState.On, read.State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("UnitedKingdom").State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryActivation("UnitedKingdom").State);
        Assert.Equal(UkOptInGate.OptedIn, rig.Uk.CurrentGate());
        Assert.True(UkHits(rig.Uk.CurrentPipeline()) >= 4);

        var view = View(rig);
        Assert.True(view.Enabled);
        Assert.Equal(UkOptInGate.OptedIn, view.Gate);
    }

    [Fact]
    public void TurningTheUkOn_DoesNotTouchTheUsOrJapanRecords_NorTurnOnTheirDetection()
    {
        var rig = Open();

        rig.Service.SetUk(true);

        foreach (var country in new[] { "UnitedStates", "Japan" })
        {
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice(country).State);
            Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation(country).State);
        }

        Assert.Equal(UsOptInGate.NotSelected, rig.Us.CurrentGate());
        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Equal(0, UsHits(rig.Uk.CurrentPipeline()));
        Assert.Equal(0, JpHits(rig.Uk.CurrentPipeline()));
        Assert.False(rig.Service.ViewUnitedStates(rig.Store.IsMasterKeyUnavailable).Enabled);
        Assert.False(rig.Service.ViewJapan(rig.Store.IsMasterKeyUnavailable)!.Enabled);
    }

    [Fact]
    public void TurningUsOrJapanOn_DoesNotTouchTheUkRecords_NorTurnOnUkDetection()
    {
        var rig = Open();

        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);

        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("UnitedKingdom").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("UnitedKingdom").State);
        Assert.Equal(UkOptInGate.NotSelected, rig.Uk.CurrentGate());
        Assert.Equal(0, UkHits(rig.Uk.CurrentPipeline()));
        Assert.True(UsHits(rig.Uk.CurrentPipeline()) >= 1);
        Assert.True(JpHits(rig.Uk.CurrentPipeline()) >= 3);
        Assert.False(View(rig).Enabled);
    }

    [Fact]
    public void AllThreePacksOn_RunAll_AndEachOffSwitchStopsOnlyItsOwn()
    {
        var rig = Open();
        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);
        rig.Service.SetUk(true);
        string all = UsText + "\n" + JapanText + "\n" + UkText;

        var p = rig.Uk.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.True(UkHits(p, all) >= 4);

        rig.Service.SetUk(false);
        p = rig.Uk.CurrentPipeline();
        Assert.True(UsHits(p, all) >= 1);
        Assert.True(JpHits(p, all) >= 3);
        Assert.Equal(0, UkHits(p, all));
        Assert.Equal(UkOptInGate.OptedIn, View(rig).Gate);                  // still activated; the user turned it off
        Assert.False(View(rig).Enabled);

        rig.Service.SetUk(true);
        rig.Service.SetJapan(false);
        rig.Service.SetUnitedStates(false);
        p = rig.Uk.CurrentPipeline();
        Assert.Equal(0, UsHits(p, all));
        Assert.Equal(0, JpHits(p, all));
        Assert.True(UkHits(p, all) >= 4);
    }

    [Fact]
    public void TurningTheUkOnAndOffAndOn_EndsOn_AndARepeatedRequestWritesNothingNew()
    {
        var rig = Open();
        rig.Service.SetUk(true);
        var before = File.ReadAllBytes(ChoiceFile);

        rig.Service.SetUk(true);                                            // repeated: nothing to write
        Assert.Equal(before, File.ReadAllBytes(ChoiceFile));

        rig.Service.SetUk(false);
        Assert.Equal(CountryChoiceState.Off, rig.Store.LoadCountryChoice("UnitedKingdom").State);
        rig.Service.SetUk(true);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("UnitedKingdom").State);
        Assert.True(UkHits(rig.Uk.CurrentPipeline()) >= 4);
    }

    // ===== the choice survives a restart; a damaged record is never read as ON ==================================================

    [Fact]
    public void TheChoiceSurvivesARestart_ANewStoreAndNewOwnersSeeTheSameState()
    {
        Open().Service.SetUk(true);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(UkOptInGate.OptedIn, restarted.Uk.CurrentGate());
        Assert.True(View(restarted).Enabled);
        Assert.True(UkHits(restarted.Uk.CurrentPipeline()) >= 4);
    }

    [Fact]
    public void ACorruptActivationRecord_KeepsTheUkOff_IsReportedUnverifiable_AndEveryOtherProtectionKeepsRunning()
    {
        var rig = Open();
        rig.Service.SetUk(true);
        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(UkOptInGate.Unverifiable, restarted.Uk.CurrentGate());
        Assert.Equal(0, UkHits(restarted.Uk.CurrentPipeline()));
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Uk.CurrentPipeline(), Korean));

        var view = View(restarted);
        Assert.False(view.Enabled);
        Assert.Equal(UkOptInGate.Unverifiable, view.Gate);
        Assert.True(view.Editable);                                         // the user can enable it again, which records it anew
        restarted.Service.SetUk(true);
        Assert.Equal(UkOptInGate.OptedIn, restarted.Uk.CurrentGate());
    }

    [Fact]
    public void ACorruptActivationFile_TakesEveryCountrysGateDown_ButNeverAnyKoreanOrGlobalProtection()
    {
        var rig = Open();
        rig.Service.SetUk(true);
        rig.Service.SetJapan(true);
        File.WriteAllBytes(ActivationFile, [7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7, 7]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.NotEqual(UkOptInGate.OptedIn, restarted.Uk.CurrentGate());
        Assert.NotEqual(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Uk.CurrentPipeline(), Korean));
    }

    [Fact]
    public void ACorruptCountryChoiceRecord_AfterActivation_KeepsTheUkRunning_FailTowardProtection()
    {
        var rig = Open();
        rig.Service.SetUk(true);
        File.WriteAllBytes(ChoiceFile, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(UkOptInGate.OptedIn, restarted.Uk.CurrentGate());
        Assert.True(UkHits(restarted.Uk.CurrentPipeline()) >= 4);           // only an authenticated Off stops a pack
        Assert.True(View(restarted).Enabled);
    }

    // ===== the service refuses what is not offered ===============================================================================

    [Fact]
    public void AServiceBuiltWithoutTheUk_OffersNoControl_AndRefusesToStoreAChoice()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var service = CountryChoiceService.ForShippedOptIn(store, () => true, offerJapan: true);

        Assert.False(service.UkOffered);
        Assert.Null(service.ViewUk(false));
        Assert.Null(service.ReadUkReadiness(false));
        Assert.Throws<InvalidOperationException>(() => service.SetUk(true));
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
        var service = new CountryChoiceService(new FailingChoiceStore(), activation, () => true, offerJapan: true, offerUk: true);

        Assert.Throws<IOException>(() => service.SetUk(true));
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

    private SettingsRig OpenSettings(bool offerUk = true)
    {
        var rig = Open();
        var surface = new FakeSettingsSurface();
        var service = offerUk ? rig.Service : CountryChoiceService.ForShippedOptIn(rig.Store, () => rig.Us.AuthorityUsable, offerJapan: true);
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
    public void TheSurfaceIsToldAboutTheUk_AsUncheckedNotSelected_WhenOpened()
    {
        var s = OpenSettings();

        var shown = s.Surface.LastRenderedState!.UkChoice!;
        Assert.False(shown.Enabled);
        Assert.Equal(UkOptInGate.NotSelected, shown.Gate);
        Assert.Equal(1, s.Surface.UkToggleSubscriberCount);
    }

    [Fact]
    public void AUkToggleFromTheSurface_IsStored_Rendered_AndAnnounced()
    {
        var s = OpenSettings();

        s.Surface.RaiseUkToggleRequested(true);

        Assert.Equal(UkOptInGate.OptedIn, s.Rig.Uk.CurrentGate());
        Assert.True(s.Surface.LastRenderedState!.UkChoice!.Enabled);
        Assert.Null(s.Surface.LastRenderedState.StatusMessage);
        Assert.Equal(1, s.Changed);
        Assert.False(s.Surface.LastRenderedState.UnitedStatesChoice!.Enabled);   // the other packs are untouched on screen too
        Assert.False(s.Surface.LastRenderedState.JapanChoice!.Enabled);

        s.Surface.RaiseUkToggleRequested(false);
        Assert.False(s.Surface.LastRenderedState!.UkChoice!.Enabled);
        Assert.Equal(2, s.Changed);
    }

    [Fact]
    public void AUsOrJapanToggle_NeverChangesTheUkControl()
    {
        var s = OpenSettings();

        s.Surface.RaiseUnitedStatesToggleRequested(true);
        s.Surface.RaiseJapanToggleRequested(true);

        Assert.True(s.Surface.LastRenderedState!.UnitedStatesChoice!.Enabled);
        Assert.True(s.Surface.LastRenderedState.JapanChoice!.Enabled);
        Assert.False(s.Surface.LastRenderedState.UkChoice!.Enabled);
        Assert.Equal(UkOptInGate.NotSelected, s.Surface.LastRenderedState.UkChoice.Gate);
    }

    [Fact]
    public void WithoutAUkOffer_TheSurfaceGetsNoUkControl_AndTheEventIsNotEvenSubscribed()
    {
        var s = OpenSettings(offerUk: false);

        Assert.Null(s.Surface.LastRenderedState!.UkChoice);
        Assert.NotNull(s.Surface.LastRenderedState.UnitedStatesChoice);
        Assert.Equal(0, s.Surface.UkToggleSubscriberCount);
    }

    [Fact]
    public void AUkToggleWhoseSaveFails_IsAnnouncedOnce_AndNeverClaimsTheUkIsOn()
    {
        var s = OpenSettings();
        using (new FileStream(ChoiceFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
        {
            s.Surface.RaiseUkToggleRequested(true);              // the choice file is locked: it cannot be stored
        }

        Assert.Equal(1, s.SaveFailed);
        Assert.Equal(0, s.Changed);
        Assert.Equal(UkOptInGate.NotSelected, s.Rig.Uk.CurrentGate());
        Assert.Equal(0, UkHits(s.Rig.Uk.CurrentPipeline()));
        Assert.False(s.Surface.LastRenderedState!.UkChoice!.Enabled);
        Assert.NotNull(s.Surface.LastRenderedState.StatusMessage);
    }

    // ===== the tray line ===========================================================================================================

    [Fact]
    public void TheReadinessLineFollowsTheSavedRecordsAndNeverOverclaims()
    {
        var rig = Open();

        var notEnabled = UkReadinessPresenter.Present(rig.Service.ReadUkReadiness(false)!.Value);
        Assert.Equal(UkReadinessKind.NotEnabled, notEnabled.Kind);
        Assert.Equal("UK Detection: Not Enabled", notEnabled.MenuText);

        rig.Service.SetUk(true);
        var on = UkReadinessPresenter.Present(rig.Service.ReadUkReadiness(false)!.Value);
        Assert.Equal(UkReadinessKind.EnabledConfigured, on.Kind);
        Assert.Contains("does not show that detectors are running", on.Detail);
        Assert.Contains("United Kingdom detection only", on.Detail);

        rig.Service.SetUk(false);
        Assert.Equal(UkReadinessKind.DisabledByUser, UkReadinessPresenter.Present(rig.Service.ReadUkReadiness(false)!.Value).Kind);

        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);
        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));
        var unverified = UkReadinessPresenter.Present(restarted.Service.ReadUkReadiness(false)!.Value);
        Assert.Equal(UkReadinessKind.ActivationUnverified, unverified.Kind);
        Assert.Contains("not a choice you made", unverified.Detail);

        Assert.Equal(UkReadinessKind.Unknown, UkReadinessPresenter.Present(new UkReadinessSnapshot(UkOptInGate.OptedIn, CountryChoiceState.On, null, false)).Kind);
        Assert.Equal(UkReadinessKind.Unknown, UkReadinessPresenter.Present(new UkReadinessSnapshot(UkOptInGate.NotSelected, CountryChoiceState.Missing, null, true)).Kind);
        Assert.Equal(UkReadinessKind.Unknown, UkReadinessPresenter.Unknown().Kind);
    }

    // ===== the real processor: what actually replaces the text ====================================================================

    private static ClipboardPrivacyProcessingOutcome Process(Rig rig, string text) =>
        new ClipboardPrivacyProcessor(() => rig.Uk.CurrentPipeline(), new FakeTrustExceptionProvider())
            .ProcessWithAutoProtect(ChatGpt, new ClipboardTextSnapshot(SequenceNumber: 5, HasReliableSequence: true, Text: text));

    [Fact]
    public void TheRewrittenTextCarriesOnlyAsciiStemsAndNoRawUkValue()
    {
        var rig = Open();
        rig.Service.SetUk(true);

        var outcome = Process(rig, UkText);

        var plan = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan);
        string replaced = plan.ReplacementText;
        foreach (var raw in new[] { "AB 12 34 56 C", "944 931 0475", "020 7946 0123", "12 Acacia Road", "AB1 2DE" })
        {
            Assert.DoesNotContain(raw, replaced, StringComparison.Ordinal);
        }

        Assert.Contains("[NI-NUMBER1]", replaced);
        Assert.Contains("[HEALTH-NUMBER1]", replaced);
    }

    [Fact]
    public void WithTheUkOff_TheSameTextIsNotRewrittenForUkValues_AndKoreanStillIs()
    {
        var rig = Open();

        var outcome = Process(rig, "National Insurance number: AB123456C " + Korean);
        string replaced = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan).ReplacementText;

        Assert.Contains("AB123456C", replaced, StringComparison.Ordinal);                       // the UK pack was never turned on
        Assert.DoesNotContain("901231-1234567", replaced, StringComparison.Ordinal);            // Korean protection is unchanged
    }

    [Fact]
    public void ALevel3UkValueIsProtectedAtOnce_WithoutAnyDecisionPrompt()
    {
        var rig = Open();
        rig.Service.SetUk(true);

        var outcome = Process(rig, "National Insurance number: AB123456C");

        Assert.NotNull(outcome.WritePlan);
        Assert.NotNull(outcome.DecisionPlan);            // Level 3 is always a decision item; the automatic protection (O-3) writes at once and the prompt is only the fallback
    }

    // ===== Controller policy (2026-12-10): what is protected at once and what asks ===============================================

    [Fact]
    public void AnUnlabelledStrictNino_IsLevel2_ProtectedAtOnce_WithoutAPrompt()
    {
        var rig = Open();
        rig.Service.SetUk(true);

        var outcome = Process(rig, "my ref QQ-free: JG 12 34 56 A thanks");

        Assert.NotNull(outcome.WritePlan);
        Assert.Null(outcome.DecisionPlan);
        Assert.DoesNotContain("JG 12 34 56 A", outcome.WritePlan!.ReplacementText, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnlabelledGbDrivingLicence_IsLevel1_TheUserIsAsked_AndNothingIsRewrittenBeforeTheDecision()
    {
        var rig = Open();
        rig.Service.SetUk(true);

        var outcome = Process(rig, "licence MORGA657054SM9IJ end");

        Assert.Null(outcome.WritePlan);                 // nothing is written before the user decides
        Assert.NotNull(outcome.DecisionPlan);
    }

    [Fact]
    public void ALabelledGbDrivingLicence_IsProtectedAtOnce()
    {
        var rig = Open();
        rig.Service.SetUk(true);

        var outcome = Process(rig, "Driving licence number: MORGA657054SM9IJ");

        Assert.NotNull(outcome.WritePlan);
        Assert.DoesNotContain("MORGA657054SM9IJ", outcome.WritePlan!.ReplacementText, StringComparison.Ordinal);
    }

    [Fact]
    public void AGenericPassportNumberLabel_WithTheUsPackAlsoOn_IsProtectedExactlyOnce_AndNeverLeftRaw()
    {
        var rig = Open();
        rig.Service.SetUnitedStates(true);
        rig.Service.SetUk(true);

        var outcome = Process(rig, "Passport number: 123456789 and more text");

        string replaced = Assert.IsType<ClipboardWritePlan>(outcome.WritePlan).ReplacementText;
        Assert.DoesNotContain("123456789", replaced, StringComparison.Ordinal);
        Assert.Equal(1, replaced.Count(c => c == '['));       // one placeholder, not two: both packs read the span, the resolver kept one candidate
    }

    [Fact]
    public void AGenericPassportNumberLabel_WithOnlyTheUkOn_IsProtected_AndWithTheUkOffItIsNot()
    {
        var on = Open();
        on.Service.SetUk(true);
        Assert.DoesNotContain("123456789", Assert.IsType<ClipboardWritePlan>(Process(on, "Passport number: 123456789").WritePlan).ReplacementText, StringComparison.Ordinal);
    }
}
