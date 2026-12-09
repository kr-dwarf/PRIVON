using Privon.App;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.1, 041-JP-WP01). The shipped Japan opt-in: until the user has explicitly activated Japan detection the product serves exactly
// what it served before (the shipped pipeline, or the U.S. pipeline if the user activated that), and no Japan detector exists; an intact activation hands the
// decision to the same per-country choice contract the U.S. pack follows; an activation that cannot be verified keeps Japan off and says so. The two packs are
// independent in the store, in the pipeline and on the screen.
//
// Real: the store (real files, real key), both gated owners, the CountryChoiceService, the SettingsCoordinator, the real DetectionPipeline, the real
// PrivonAppComposition graph. Simulated: the user -- a test calls the service or raises the surface event the way the window does.
public sealed class JapanShippedOptInTests : IDisposable
{
    private const string JapanText = "氏名：山田 太郎\nマイナンバー：123456789018\n電話 090-1234-5678\n住所 東京都千代田区千代田1-1";
    private const string UsText = "SSN: 321-54-9876";
    private const string Korean = "연락처 010-1234-5678 이메일 user@example.test 901231-1234567 카드 4111 1111 1111 1111 서버 192.168.10.20";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "JapanShippedOptIn", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private string ActivationFile => Path.Combine(_root, "country-activation.bin");

    private string ChoiceFile => Path.Combine(_root, "country-settings.bin");

    private sealed class Rig(PrivonLocalStore store, UsGatedOptInOwner us, JpGatedOptInOwner jp, CountryChoiceService service)
    {
        public PrivonLocalStore Store { get; } = store;
        public UsGatedOptInOwner Us { get; } = us;
        public JpGatedOptInOwner Jp { get; } = jp;
        public CountryChoiceService Service { get; } = service;
    }

    private Rig Open(PrivonLocalStore? store = null)
    {
        store ??= PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        _disposables.Add(us);
        _disposables.Add(jp);
        return new Rig(store, us, jp, CountryChoiceService.ForShippedOptIn(store, () => us.AuthorityUsable, offerJapan: true));
    }

    private static int JpHits(DetectionPipeline p, string text = JapanText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("jp.", StringComparison.Ordinal));

    private static int UsHits(DetectionPipeline p, string text = UsText) =>
        p.Detect(text).Candidates.Count(c => c.DetectorId.Value.StartsWith("us.", StringComparison.Ordinal));

    private static string Key(DetectionCandidate c) => $"{c.PiiType}|{c.Span}|{c.Canonical?.Value}|{c.RiskLevel}";

    private static List<string> Keys(DetectionPipeline p, string text) => p.Detect(text).Candidates.OrderBy(c => c.Span.Start).Select(Key).ToList();

    private static JapanChoiceView View(Rig rig) => rig.Service.ViewJapan(rig.Store.IsMasterKeyUnavailable)!;

    // ===== not selected =========================================================================================================

    [Fact]
    public void NotSelected_NoJapanDetectorRuns_NothingIsWritten_AndThePipelineIsTheUsOwnersOwn()
    {
        var rig = Open();

        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Same(rig.Us.CurrentPipeline(), rig.Jp.CurrentPipeline());
        Assert.Equal(0, JpHits(rig.Jp.CurrentPipeline()));
        Assert.False(File.Exists(ActivationFile));
        Assert.False(File.Exists(ChoiceFile));
    }

    [Fact]
    public void NotSelected_KoreanGlobalAndUsTextIsExactlyTheShippedDefault()
    {
        var rig = Open();
        var shipped = DetectionPipeline.CreateDefault();

        Assert.Equal(Keys(shipped, Korean), Keys(rig.Jp.CurrentPipeline(), Korean));
        Assert.Equal(Keys(shipped, JapanText), Keys(rig.Jp.CurrentPipeline(), JapanText));
        Assert.Equal(Keys(shipped, UsText), Keys(rig.Jp.CurrentPipeline(), UsText));
    }

    [Fact]
    public void NotSelected_TheControlIsUncheckedNotSelectedAndEditable()
    {
        var rig = Open();
        Assert.True(rig.Service.JapanOffered);

        var view = View(rig);
        Assert.False(view.Enabled);
        Assert.Equal(JpOptInGate.NotSelected, view.Gate);
        Assert.True(view.Editable);
    }

    [Fact]
    public void AStoredOnChoiceWithoutAnActivation_IsNotAnActivation()
    {
        PrivonLocalStore.OpenOrCreate(_root).SaveCountryChoice("Japan", enabled: true, CountryChoiceOrigin.SettingsUserAction);
        var rig = Open();

        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Equal(0, JpHits(rig.Jp.CurrentPipeline()));
        Assert.False(View(rig).Enabled);
    }

    // ===== turning it on / off through the service ==============================================================================

    [Fact]
    public void TurningJapanOn_RecordsChoiceThenActivation_AndTheVeryNextScanRunsJapan()
    {
        var rig = Open();

        var read = rig.Service.SetJapan(true);

        Assert.Equal(CountryChoiceState.On, read.State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Japan").State);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryActivation("Japan").State);
        Assert.Equal(JpOptInGate.OptedIn, rig.Jp.CurrentGate());
        Assert.True(JpHits(rig.Jp.CurrentPipeline()) >= 4);

        var view = View(rig);
        Assert.True(view.Enabled);
        Assert.Equal(JpOptInGate.OptedIn, view.Gate);
    }

    [Fact]
    public void TurningJapanOn_DoesNotTouchTheUnitedStatesRecords_NorTurnOnUsDetection()
    {
        var rig = Open();

        rig.Service.SetJapan(true);

        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("UnitedStates").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("UnitedStates").State);
        Assert.Equal(UsOptInGate.NotSelected, rig.Us.CurrentGate());
        Assert.Equal(0, UsHits(rig.Jp.CurrentPipeline()));
        Assert.False(rig.Service.ViewUnitedStates(rig.Store.IsMasterKeyUnavailable).Enabled);
    }

    [Fact]
    public void TurningUsOn_DoesNotTouchTheJapanRecords_NorTurnOnJapanDetection()
    {
        var rig = Open();

        rig.Service.SetUnitedStates(true);

        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryChoice("Japan").State);
        Assert.Equal(CountryChoiceState.Missing, rig.Store.LoadCountryActivation("Japan").State);
        Assert.Equal(JpOptInGate.NotSelected, rig.Jp.CurrentGate());
        Assert.Equal(0, JpHits(rig.Jp.CurrentPipeline()));
        Assert.True(UsHits(rig.Jp.CurrentPipeline()) >= 1);
        Assert.False(View(rig).Enabled);
    }

    [Fact]
    public void BothPacksOn_RunBoth_AndEachOffSwitchStopsOnlyItsOwn()
    {
        var rig = Open();
        rig.Service.SetUnitedStates(true);
        rig.Service.SetJapan(true);
        string both = UsText + "\n" + JapanText;

        Assert.True(UsHits(rig.Jp.CurrentPipeline(), both) >= 1);
        Assert.True(JpHits(rig.Jp.CurrentPipeline(), both) >= 4);

        rig.Service.SetJapan(false);
        Assert.True(UsHits(rig.Jp.CurrentPipeline(), both) >= 1);
        Assert.Equal(0, JpHits(rig.Jp.CurrentPipeline(), both));
        Assert.False(View(rig).Enabled);
        Assert.Equal(JpOptInGate.OptedIn, View(rig).Gate);                  // still activated; the user turned it off

        rig.Service.SetJapan(true);
        rig.Service.SetUnitedStates(false);
        Assert.Equal(0, UsHits(rig.Jp.CurrentPipeline(), both));
        Assert.True(JpHits(rig.Jp.CurrentPipeline(), both) >= 4);
    }

    [Fact]
    public void TurningJapanOnAndOffAndOn_EndsOn_AndARepeatedRequestWritesNothingNew()
    {
        var rig = Open();
        rig.Service.SetJapan(true);
        var before = File.ReadAllBytes(ChoiceFile);

        rig.Service.SetJapan(true);                                         // repeated: nothing to write
        Assert.Equal(before, File.ReadAllBytes(ChoiceFile));

        rig.Service.SetJapan(false);
        Assert.Equal(CountryChoiceState.Off, rig.Store.LoadCountryChoice("Japan").State);
        rig.Service.SetJapan(true);
        Assert.Equal(CountryChoiceState.On, rig.Store.LoadCountryChoice("Japan").State);
        Assert.True(JpHits(rig.Jp.CurrentPipeline()) >= 4);
    }

    // ===== the choice survives a restart; a damaged record is never read as ON ==================================================

    [Fact]
    public void TheChoiceSurvivesARestart_ANewStoreAndNewOwnersSeeTheSameState()
    {
        Open().Service.SetJapan(true);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.True(View(restarted).Enabled);
        Assert.True(JpHits(restarted.Jp.CurrentPipeline()) >= 4);
    }

    [Fact]
    public void ACorruptActivationRecord_KeepsJapanOff_IsReportedUnverifiable_AndKoreanGlobalKeepRunning()
    {
        var rig = Open();
        rig.Service.SetJapan(true);
        File.WriteAllBytes(ActivationFile, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.NotEqual(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.Equal(JpOptInGate.Unverifiable, restarted.Jp.CurrentGate());
        Assert.Equal(0, JpHits(restarted.Jp.CurrentPipeline()));
        Assert.Equal(Keys(DetectionPipeline.CreateDefault(), Korean), Keys(restarted.Jp.CurrentPipeline(), Korean));

        var view = View(restarted);
        Assert.False(view.Enabled);
        Assert.Equal(JpOptInGate.Unverifiable, view.Gate);
        Assert.True(view.Editable);                                         // the user can enable it again, which records it anew
        restarted.Service.SetJapan(true);
        Assert.Equal(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
    }

    [Fact]
    public void ACorruptCountryChoiceRecord_AfterActivation_KeepsJapanRunning_FailTowardProtection()
    {
        var rig = Open();
        rig.Service.SetJapan(true);
        File.WriteAllBytes(ChoiceFile, [9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9, 9]);

        var restarted = Open(PrivonLocalStore.OpenOrCreate(_root));

        Assert.Equal(JpOptInGate.OptedIn, restarted.Jp.CurrentGate());
        Assert.True(JpHits(restarted.Jp.CurrentPipeline()) >= 4);           // only an authenticated Off stops a pack
        Assert.True(View(restarted).Enabled);
    }

    // ===== the service refuses what is not offered ===============================================================================

    [Fact]
    public void AServiceBuiltWithoutJapan_OffersNoControl_AndRefusesToStoreAChoice()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var service = CountryChoiceService.ForShippedOptIn(store, () => true);

        Assert.False(service.JapanOffered);
        Assert.Null(service.ViewJapan(false));
        Assert.Throws<InvalidOperationException>(() => service.SetJapan(true));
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
        var service = new CountryChoiceService(new FailingChoiceStore(), activation, () => true, offerJapan: true);

        Assert.Throws<IOException>(() => service.SetJapan(true));
        Assert.Equal(0, activation.Saves);                                  // the choice failed first, so no activation was recorded
    }

    // ===== the Settings coordinator and the composition ===========================================================================

    private sealed class SettingsRig
    {
        public required Rig Rig;
        public required SettingsCoordinator Coordinator;
        public required FakeSettingsSurface Surface;
        public int Changed;
    }

    private SettingsRig OpenSettings(bool offerJapan = true)
    {
        var rig = Open();
        var surface = new FakeSettingsSurface();
        var service = offerJapan ? rig.Service : CountryChoiceService.ForShippedOptIn(rig.Store, () => rig.Us.AuthorityUsable);
        var coordinator = new SettingsCoordinator(
            new ProtectionCategorySettingsService(rig.Store), new UserExceptionService(rig.Store), DetectionPipeline.CreateDefault(),
            () => rig.Store.IsMasterKeyUnavailable, () => surface, new NativeMessagingHostRegistrationCoordinator(new FakeNativeMessagingHostRegistrationEnvironment()),
            countryChoices: service);
        _disposables.Add(coordinator);
        var settings = new SettingsRig { Rig = rig, Coordinator = coordinator, Surface = surface };
        coordinator.CountryChoiceChanged += (_, _) => Interlocked.Increment(ref settings.Changed);
        coordinator.ShowRequested();
        return settings;
    }

    [Fact]
    public void TheSurfaceIsToldAboutJapan_AsUncheckedNotSelected_WhenOpened()
    {
        var s = OpenSettings();

        var shown = s.Surface.LastRenderedState!.JapanChoice!;
        Assert.False(shown.Enabled);
        Assert.Equal(JpOptInGate.NotSelected, shown.Gate);
        Assert.Equal(1, s.Surface.JapanToggleSubscriberCount);
    }

    [Fact]
    public void AJapanToggleFromTheSurface_IsStored_Rendered_AndAnnounced()
    {
        var s = OpenSettings();

        s.Surface.RaiseJapanToggleRequested(true);

        Assert.Equal(JpOptInGate.OptedIn, s.Rig.Jp.CurrentGate());
        Assert.True(s.Surface.LastRenderedState!.JapanChoice!.Enabled);
        Assert.Null(s.Surface.LastRenderedState.StatusMessage);
        Assert.Equal(1, s.Changed);
        Assert.False(s.Surface.LastRenderedState.UnitedStatesChoice!.Enabled);   // the other pack is untouched on screen too

        s.Surface.RaiseJapanToggleRequested(false);
        Assert.False(s.Surface.LastRenderedState!.JapanChoice!.Enabled);
        Assert.Equal(2, s.Changed);
    }

    [Fact]
    public void AUnitedStatesToggle_NeverChangesTheJapanControl()
    {
        var s = OpenSettings();

        s.Surface.RaiseUnitedStatesToggleRequested(true);

        Assert.True(s.Surface.LastRenderedState!.UnitedStatesChoice!.Enabled);
        Assert.False(s.Surface.LastRenderedState.JapanChoice!.Enabled);
        Assert.Equal(JpOptInGate.NotSelected, s.Surface.LastRenderedState.JapanChoice.Gate);
    }

    [Fact]
    public void WithoutAJapanOffer_TheSurfaceGetsNoJapanControl_AndTheEventIsNotEvenSubscribed()
    {
        var s = OpenSettings(offerJapan: false);

        Assert.Null(s.Surface.LastRenderedState!.JapanChoice);
        Assert.NotNull(s.Surface.LastRenderedState.UnitedStatesChoice);
        Assert.Equal(0, s.Surface.JapanToggleSubscriberCount);
    }

    [Fact]
    public void TheShippedCompositionServesTheJapanOwnersPipeline_AndOffersTheControl()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var us = UsGatedOptInOwner.CreateProduction(store);
        var jp = JpGatedOptInOwner.CreateProduction(store, us);
        var composition = new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, usGatedOwner: us, jpGatedOwner: jp);
        _disposables.Add(composition);

        Assert.NotNull(composition.DetectionPipelineSource);
        Assert.Same(us.CurrentPipeline(), composition.DetectionPipelineSource!());   // not activated: exactly the U.S. owner's pipeline

        composition.Start();
        Assert.True(composition.CountryChoices!.JapanOffered);
        composition.CountryChoices.SetJapan(true);

        Assert.True(JpHits(composition.DetectionPipelineSource!()) >= 4);            // the very next scan runs Japan
    }

    [Fact]
    public void AJapanOwnerWithoutAUsOwner_IsRefused()
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);
        var jp = JpGatedOptInOwner.CreateProduction(store, null);
        _disposables.Add(jp);

        Assert.Throws<ArgumentException>(() => new PrivonAppComposition(
            _root, new SessionLockNotificationAdapter(), new ClipboardChangeMonitor(), new ComposerTextReader(), new ForegroundChangeMonitor(),
            enableDiagnostics: false, jpGatedOwner: jp));
    }
}
