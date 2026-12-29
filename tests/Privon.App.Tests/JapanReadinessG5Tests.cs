using System.Reflection;
using Privon.App;
using Privon.Detection;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.1 ROUND 2). Covers the G5 Japan saved-state tray line and the CD-1 / G5-R2-01 country-save outcomes:
//   - JapanReadinessPresenter / CountryChoiceService.ReadJapanReadiness: pure mapping over fake store seams (no file, no key, no native call);
//   - SettingsCoordinator: a failed save and a stored save, each with a successful and a failing re-read, against fake stores and the FakeSettingsSurface;
//   - SettingsWindow: the real WPF window on an STA thread, never shown (no clipboard, no hook), drawn from the unreadable state;
//   - source-structure checks (the existing StripDocComments style) for what no runtime test here can observe.
// Nothing here touches the clipboard, the production storage root, the registry (the registration environment is the existing fake) or a native hook.
// The two coordinator rigs use a real PrivonLocalStore ONLY for the unrelated category/exception services, in a private temp directory, as the neighbouring
// CountryChoice tests do.

public sealed class JapanReadinessPresenterTests
{
    private static JapanReadinessSnapshot Snap(JpOptInGate gate, CountryChoiceState activation, CountryChoiceState? choice, bool keyUnavailable = false) =>
        new(gate, activation, choice, keyUnavailable);

    [Fact]
    public void Present_OptedIn_ChoiceOn_IsEnabledConfigured()
    {
        var p = JapanReadinessPresenter.Present(Snap(JpOptInGate.OptedIn, CountryChoiceState.On, CountryChoiceState.On));
        Assert.Equal(JapanReadinessKind.EnabledConfigured, p.Kind);
        Assert.Equal(JapanReadinessPresenter.ConfiguredMenuText, p.MenuText);
    }

    [Fact]
    public void Present_OptedIn_ChoiceOff_IsDisabledByUser()
    {
        var p = JapanReadinessPresenter.Present(Snap(JpOptInGate.OptedIn, CountryChoiceState.On, CountryChoiceState.Off));
        Assert.Equal(JapanReadinessKind.DisabledByUser, p.Kind);
        Assert.Equal(JapanReadinessPresenter.DisabledMenuText, p.MenuText);
    }

    [Theory]
    [InlineData(CountryChoiceState.Missing)]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    public void Present_OptedIn_ChoiceNotUsable_IsDefaultUnverified(CountryChoiceState choice)
    {
        var p = JapanReadinessPresenter.Present(Snap(JpOptInGate.OptedIn, CountryChoiceState.On, choice));
        Assert.Equal(JapanReadinessKind.EnabledDefaultChoiceUnverified, p.Kind);
        Assert.Equal(JapanReadinessPresenter.DefaultChoiceMenuText, p.MenuText);
    }

    [Fact]
    public void Present_NotSelected_IsNotEnabled_AndDoesNotClaimItWasNeverEnabled()
    {
        var p = JapanReadinessPresenter.Present(Snap(JpOptInGate.NotSelected, CountryChoiceState.Missing, null));
        Assert.Equal(JapanReadinessKind.NotEnabled, p.Kind);
        Assert.Contains("not proof", p.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Present_NotSelectedWithKeyUnavailable_IsUnknown()
    {
        var p = JapanReadinessPresenter.Present(Snap(JpOptInGate.NotSelected, CountryChoiceState.Missing, null, keyUnavailable: true));
        Assert.Equal(JapanReadinessKind.Unknown, p.Kind);
    }

    [Theory]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    public void Present_Unverifiable_IsActivationUnverified(CountryChoiceState activation)
    {
        var p = JapanReadinessPresenter.Present(Snap(JpOptInGate.Unverifiable, activation, null));
        Assert.Equal(JapanReadinessKind.ActivationUnverified, p.Kind);
        Assert.Equal(JapanReadinessPresenter.UnverifiedMenuText, p.MenuText);
    }

    [Fact]
    public void Present_Unverifiable_GenericCase_NamesTheSharedFileReplacement_ButNewerVersionAndNoKeyDoNot()
    {
        var generic = JapanReadinessPresenter.Present(Snap(JpOptInGate.Unverifiable, CountryChoiceState.Corrupt, null));
        var newer = JapanReadinessPresenter.Present(Snap(JpOptInGate.Unverifiable, CountryChoiceState.UnknownVersion, null));
        var noKey = JapanReadinessPresenter.Present(Snap(JpOptInGate.Unverifiable, CountryChoiceState.Unauthenticated, null, keyUnavailable: true));
        Assert.Contains(JapanReadinessPresenter.SharedFileNote, generic.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(JapanReadinessPresenter.SharedFileNote, newer.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(JapanReadinessPresenter.SharedFileNote, noKey.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Present_OptedInWithoutChoice_OrWithKeyUnavailable_IsUnknown()
    {
        Assert.Equal(JapanReadinessKind.Unknown, JapanReadinessPresenter.Present(Snap(JpOptInGate.OptedIn, CountryChoiceState.On, null)).Kind);
        Assert.Equal(JapanReadinessKind.Unknown, JapanReadinessPresenter.Present(Snap(JpOptInGate.OptedIn, CountryChoiceState.On, CountryChoiceState.On, keyUnavailable: true)).Kind);
    }

    [Fact]
    public void Unknown_NamesNoState()
    {
        var p = JapanReadinessPresenter.Unknown();
        Assert.Equal(JapanReadinessKind.Unknown, p.Kind);
        Assert.Equal(JapanReadinessPresenter.UnknownMenuText, p.MenuText);
        Assert.Contains("Do not assume", p.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void AllTexts_NeverClaimProtectionDetectorReadinessOrOtherCountries()
    {
        var all = new List<JapanReadinessPresentation> { JapanReadinessPresenter.Unknown() };
        foreach (var gate in Enum.GetValues<JpOptInGate>())
            foreach (var act in Enum.GetValues<CountryChoiceState>())
                foreach (var choice in new CountryChoiceState?[] { null }.Concat(Enum.GetValues<CountryChoiceState>().Select(c => (CountryChoiceState?)c)))
                    foreach (var key in new[] { false, true })
                        all.Add(JapanReadinessPresenter.Present(Snap(gate, act, choice, key)));

        foreach (var p in all)
        {
            // the one sentence that DENIES those claims is removed first; everything else must not mention them at all
            string text = (p.MenuText + " " + p.Detail).Replace(JapanReadinessPresenter.SettingsOnlyNote, "");
            Assert.DoesNotContain("Korean", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Global", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("070", text, StringComparison.Ordinal);
            Assert.DoesNotContain("protected", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("running", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("safe", text, StringComparison.OrdinalIgnoreCase);
        }
    }
}

public sealed class CountryChoiceServiceJapanReadinessTests
{
    private sealed class Plan
    {
        public int Loads;
        public int Saves;
        public int ThrowFromLoad = int.MaxValue;
    }

    private sealed class ChoiceStore(Plan plan, CountryChoiceState state = CountryChoiceState.Missing) : ICountryChoiceStore
    {
        public CountryChoiceState State = state;
        public int ChoiceLoads;
        public CountryChoiceRead Load(string country)
        {
            plan.Loads++; ChoiceLoads++;
            if (plan.Loads >= plan.ThrowFromLoad) throw new IOException("synthetic read failure");
            return new CountryChoiceRead(State, 1);
        }

        public void Save(string country, bool enabled, CountryChoiceOrigin origin)
        {
            plan.Saves++;
            State = enabled ? CountryChoiceState.On : CountryChoiceState.Off;
        }
    }

    private sealed class ActivationStore(Plan plan, CountryChoiceState state = CountryChoiceState.Missing) : ICountryActivationStore
    {
        public CountryChoiceState State = state;
        public int ActivationLoads;
        public CountryChoiceRead Load(string country)
        {
            plan.Loads++; ActivationLoads++;
            if (plan.Loads >= plan.ThrowFromLoad) throw new IOException("synthetic read failure");
            return new CountryChoiceRead(State, 1);
        }

        public void Save(string country, CountryChoiceOrigin origin)
        {
            plan.Saves++;
            State = CountryChoiceState.On;
        }
    }

    [Fact]
    public void ReadJapanReadiness_NotOffered_ReturnsNull_AndLoadsNothing()
    {
        var plan = new Plan();
        var service = new CountryChoiceService(new ChoiceStore(plan), new ActivationStore(plan), () => true, offerJapan: false);
        Assert.Null(service.ReadJapanReadiness(masterKeyUnavailable: false));
        Assert.Equal(0, plan.Loads);
        Assert.Null(new CountryChoiceService(new ChoiceStore(plan)).ReadJapanReadiness(false));
    }

    [Fact]
    public void ReadJapanReadiness_ActivationMissing_LoadsActivationOnly_ChoiceNull()
    {
        var plan = new Plan(); var choice = new ChoiceStore(plan, CountryChoiceState.On); var act = new ActivationStore(plan, CountryChoiceState.Missing);
        var s = new CountryChoiceService(choice, act, () => true, offerJapan: true).ReadJapanReadiness(false)!.Value;
        Assert.Equal(JpOptInGate.NotSelected, s.Gate);
        Assert.Null(s.Choice);
        Assert.Equal(1, act.ActivationLoads);
        Assert.Equal(0, choice.ChoiceLoads);
    }

    [Fact]
    public void ReadJapanReadiness_ActivationOn_LoadsChoiceOnce()
    {
        var plan = new Plan(); var choice = new ChoiceStore(plan, CountryChoiceState.Off); var act = new ActivationStore(plan, CountryChoiceState.On);
        var s = new CountryChoiceService(choice, act, () => true, offerJapan: true).ReadJapanReadiness(false)!.Value;
        Assert.Equal(JpOptInGate.OptedIn, s.Gate);
        Assert.Equal(CountryChoiceState.Off, s.Choice);
        Assert.Equal(1, act.ActivationLoads);
        Assert.Equal(1, choice.ChoiceLoads);
    }

    [Theory]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    [InlineData(CountryChoiceState.UnknownVersion)]
    public void ReadJapanReadiness_ActivationUnverified_DoesNotLoadChoice(CountryChoiceState activation)
    {
        var plan = new Plan(); var choice = new ChoiceStore(plan); var act = new ActivationStore(plan, activation);
        var s = new CountryChoiceService(choice, act, () => true, offerJapan: true).ReadJapanReadiness(false)!.Value;
        Assert.Equal(JpOptInGate.Unverifiable, s.Gate);
        Assert.Equal(0, choice.ChoiceLoads);
    }

    [Fact]
    public void ReadJapanReadiness_NeverSaves_AndPassesTheKeyFlagThrough()
    {
        var plan = new Plan();
        var service = new CountryChoiceService(new ChoiceStore(plan, CountryChoiceState.On), new ActivationStore(plan, CountryChoiceState.On), () => true, offerJapan: true);
        Assert.True(service.ReadJapanReadiness(masterKeyUnavailable: true)!.Value.MasterKeyUnavailable);
        Assert.False(service.ReadJapanReadiness(masterKeyUnavailable: false)!.Value.MasterKeyUnavailable);
        Assert.Equal(0, plan.Saves);
    }

    [Fact]
    public void ReadJapanReadiness_LoadThrows_PropagatesRatherThanReturningAState()
    {
        var plan = new Plan { ThrowFromLoad = 1 };
        var service = new CountryChoiceService(new ChoiceStore(plan), new ActivationStore(plan, CountryChoiceState.On), () => true, offerJapan: true);
        Assert.Throws<IOException>(() => service.ReadJapanReadiness(false));
    }

    [Fact]
    public void SetJapan_ActivationSaveThrowsAfterChoiceSaved_ReadReflectsActualState()
    {
        var plan = new Plan();
        var choice = new ChoiceStore(plan);
        var service2 = new CountryChoiceService(choice, new FailingActivation(plan, new ActivationStore(plan)), () => true, offerJapan: true);

        Assert.Throws<IOException>(() => service2.SetJapan(true));   // the choice saves, then the activation save throws
        var s = service2.ReadJapanReadiness(false)!.Value;
        Assert.Equal(CountryChoiceState.On, choice.State);        // the choice WAS saved
        Assert.Equal(JpOptInGate.NotSelected, s.Gate);            // but no activation exists: the read shows what is really stored
        Assert.Null(s.Choice);
    }

    private sealed class FailingActivation(Plan plan, ActivationStore inner) : ICountryActivationStore
    {
        public CountryChoiceRead Load(string country) => inner.Load(country);
        public void Save(string country, CountryChoiceOrigin origin) { plan.Saves++; throw new IOException("synthetic activation save failure"); }
    }
}

// ===== coordinator: failed / stored save x successful / failing re-read =======================================================================

public sealed class CountrySaveOutcomeRenderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "CountrySaveOutcome", Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> _disposables = [];

    public void Dispose()
    {
        foreach (var d in _disposables) { try { d.Dispose(); } catch (Exception) { } }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed class Plan
    {
        public int Loads;
        public int Saves;
        public int ThrowFromLoad = int.MaxValue;
        public bool SaveThrows;
    }

    private sealed class ChoiceStore(Plan plan) : ICountryChoiceStore
    {
        public CountryChoiceState State = CountryChoiceState.Missing;
        public CountryChoiceRead Load(string country)
        {
            plan.Loads++;
            if (plan.Loads >= plan.ThrowFromLoad) throw new IOException("synthetic read failure");
            return new CountryChoiceRead(State, 1);
        }

        public void Save(string country, bool enabled, CountryChoiceOrigin origin)
        {
            plan.Saves++;
            if (plan.SaveThrows) throw new IOException("synthetic save failure");
            State = enabled ? CountryChoiceState.On : CountryChoiceState.Off;
        }
    }

    private sealed class ActivationStore(Plan plan) : ICountryActivationStore
    {
        public CountryChoiceRead Load(string country)
        {
            plan.Loads++;
            if (plan.Loads >= plan.ThrowFromLoad) throw new IOException("synthetic read failure");
            return new CountryChoiceRead(CountryChoiceState.Missing, 1);
        }

        public void Save(string country, CountryChoiceOrigin origin) => plan.Saves++;
    }

    // A surface that can be told to fail every redraw and/or its Close, and that counts both.
#pragma warning disable CS0067
    private sealed class FlakySurface : ISettingsSurface
    {
        public bool ThrowOnRender;
        public bool CloseThrows;
        public int CloseCalls;
        public readonly List<SettingsViewState> Rendered = [];
        public SettingsViewState? Last => Rendered.Count > 0 ? Rendered[^1] : null;
        public event EventHandler? Closed;
        public event EventHandler<bool>? PhoneToggleRequested;
        public event EventHandler<bool>? EmailToggleRequested;
        public event EventHandler<bool>? UnitedStatesToggleRequested;
        public event EventHandler<bool>? JapanToggleRequested;
        public event EventHandler<bool>? UkToggleRequested;
        public event EventHandler<bool>? BrToggleRequested;
        public event EventHandler<bool>? InToggleRequested;
        public event EventHandler<bool>? CaToggleRequested;
        public event EventHandler<bool>? AuToggleRequested;
        public event EventHandler<Privon.Detection.ReplacementLanguage>? ReplacementLanguageChangeRequested { add { } remove { } }
        public event EventHandler? ResetProtectionScopeRequested;
        public event EventHandler<AddExceptionRequest>? AddExceptionRequested;
        public event EventHandler<UserExceptionValue>? DeleteExceptionRequested;
        public event EventHandler? ResetExceptionsRequested;
        public event EventHandler? ChromeNativeMessagingProvisionRequested;
        public event EventHandler? ChromeNativeMessagingRepairRequested;
        public event EventHandler? EdgeNativeMessagingProvisionRequested;
        public event EventHandler? EdgeNativeMessagingRepairRequested;
        public void Show() { }
        public void Activate() { }
        public void Close() { CloseCalls++; if (CloseThrows) throw new InvalidOperationException("synthetic close failure"); Closed?.Invoke(this, EventArgs.Empty); }
        public void RenderState(SettingsViewState state)
        {
            if (ThrowOnRender) throw new InvalidOperationException("synthetic render failure");
            Rendered.Add(state);
        }

        public void RaiseUs(bool desired) => UnitedStatesToggleRequested?.Invoke(this, desired);
        public void RaiseJp(bool desired) => JapanToggleRequested?.Invoke(this, desired);
    }
#pragma warning restore CS0067

    private sealed class Rig
    {
        public required SettingsCoordinator Coordinator { get; init; }
        public required FlakySurface Surface { get; init; }
        public required Plan Plan { get; init; }
        public int Changed;
        public int Failed;
        public required Func<int> PipelineSourceCalls { get; init; }
    }

    private Rig Open(bool offerJapan = true)
    {
        var store = PrivonLocalStore.OpenOrCreate(_root);          // category/exception services only; the country records are the fakes below
        var plan = new Plan();
        var surface = new FlakySurface();
        int pipelineSourceCalls = 0;
        var coordinator = new SettingsCoordinator(
            new ProtectionCategorySettingsService(store), new UserExceptionService(store), DetectionPipeline.CreateDefault(),
            () => false, () => surface,
            new NativeMessagingHostRegistrationCoordinator(new FakeNativeMessagingHostRegistrationEnvironment()),
            pipelineSource: () => { Interlocked.Increment(ref pipelineSourceCalls); return DetectionPipeline.CreateDefault(); },
            countryChoices: new CountryChoiceService(new ChoiceStore(plan), new ActivationStore(plan), () => true, offerJapan));
        _disposables.Add(coordinator);
        var rig = new Rig { Coordinator = coordinator, Surface = surface, Plan = plan, PipelineSourceCalls = () => Volatile.Read(ref pipelineSourceCalls) };
        coordinator.CountryChoiceChanged += (_, _) => Interlocked.Increment(ref rig.Changed);
        coordinator.CountryChoiceSaveFailed += (_, _) => Interlocked.Increment(ref rig.Failed);
        coordinator.ShowRequested();                                // initial render: reads happen here, before the counters are armed
        plan.Loads = 0; plan.Saves = 0;
        Interlocked.Exchange(ref pipelineSourceCalls, 0);
        return rig;
    }

    private static void AssertUnreadableViews(SettingsViewState state, string message, bool japanOffered)
    {
        Assert.Equal(message, state.StatusMessage);
        var us = Assert.IsType<UnitedStatesChoiceView>(state.UnitedStatesChoice);
        Assert.False(us.Enabled);
        Assert.False(us.Editable);
        Assert.Equal(UsOptInGate.Unverifiable, us.Gate);
        if (japanOffered)
        {
            var jp = Assert.IsType<JapanChoiceView>(state.JapanChoice);
            Assert.False(jp.Enabled);
            Assert.False(jp.Editable);
            Assert.Equal(JpOptInGate.Unverifiable, jp.Gate);
        }
        else
        {
            Assert.Null(state.JapanChoice);
        }
    }

    // FailedSave: choice Load #1, Save throws, redraw Load #2.   StoredSave (OFF): Load #1, Save, Load #2 (read-back), redraw Load #3.
    private const int FailedRedrawLoad = 2;
    private const int StoredRedrawLoad = 3;

    public enum Country { UnitedStates, Japan }

    private static void Raise(Rig rig, Country c) { if (c == Country.UnitedStates) rig.Surface.RaiseUs(false); else rig.Surface.RaiseJp(false); }

    // ----- failed save ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void FailedSave_ReReadOk_ShowsStoredState_RaisesFailedOnce_NoChanged(Country c)
    {
        var rig = Open(); rig.Plan.SaveThrows = true;
        Raise(rig, c);
        Assert.Equal(SettingsCoordinator.CountryChoiceFailureMessage, rig.Surface.Last!.StatusMessage);
        Assert.Equal(1, rig.Failed);
        Assert.Equal(0, rig.Changed);
        Assert.Equal(1, rig.Plan.Saves);
    }

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void FailedSave_ReadBackThrows_RendersBothUnverifiable_RaisesFailedOnce_DoesNotThrow(Country c)
    {
        var rig = Open(); rig.Plan.SaveThrows = true; rig.Plan.ThrowFromLoad = FailedRedrawLoad;
        Raise(rig, c);                                              // must not throw
        AssertUnreadableViews(rig.Surface.Last!, SettingsCoordinator.CountrySettingsUnreadableMessage, japanOffered: true);
        Assert.Equal(1, rig.Failed);
        Assert.Equal(0, rig.Changed);
    }

    [Fact]
    public void FailedSave_ReadBackThrows_JapanNotOffered_JapanViewNull()
    {
        var rig = Open(offerJapan: false); rig.Plan.SaveThrows = true; rig.Plan.ThrowFromLoad = FailedRedrawLoad;
        Raise(rig, Country.UnitedStates);
        AssertUnreadableViews(rig.Surface.Last!, SettingsCoordinator.CountrySettingsUnreadableMessage, japanOffered: false);
    }

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void FailedSave_NoSecondSave_NoPipelineCall_WhenReadBackThrows(Country c)
    {
        var rig = Open(); rig.Plan.SaveThrows = true; rig.Plan.ThrowFromLoad = FailedRedrawLoad;
        Raise(rig, c);
        Assert.Equal(1, rig.Plan.Saves);                            // the one failed attempt; no retry
        Assert.Equal(0, rig.PipelineSourceCalls());
    }

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void FailedSave_BothRendersThrow_ClosesSurface_DoesNotThrow_RaisesFailedOnce(Country c)
    {
        var rig = Open(); rig.Plan.SaveThrows = true; rig.Surface.ThrowOnRender = true;
        Raise(rig, c);
        Assert.Equal(1, rig.Surface.CloseCalls);
        Assert.Equal(1, rig.Failed);
        Assert.Equal(0, rig.Changed);
    }

    [Fact]
    public void FailedSave_SurfaceCloseThrows_DoesNotThrow()
    {
        var rig = Open(); rig.Plan.SaveThrows = true; rig.Surface.ThrowOnRender = true; rig.Surface.CloseThrows = true;
        Raise(rig, Country.Japan);
        Assert.Equal(1, rig.Surface.CloseCalls);
        Assert.Equal(1, rig.Failed);
    }

    [Fact]
    public void FailedSave_FailedSubscriberThrows_DoesNotReachTheCaller()
    {
        var rig = Open(); rig.Plan.SaveThrows = true; rig.Plan.ThrowFromLoad = FailedRedrawLoad;
        rig.Coordinator.CountryChoiceSaveFailed += (_, _) => throw new InvalidOperationException("subscriber");
        Raise(rig, Country.UnitedStates);
        Assert.Equal(1, rig.Failed);
    }

    // ----- stored save ------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void SaveSucceeded_ReReadOk_RaisesChangedOnce_NoFailed_NoMessage(Country c)
    {
        var rig = Open();
        Raise(rig, c);
        Assert.Null(rig.Surface.Last!.StatusMessage);
        Assert.Equal(1, rig.Changed);
        Assert.Equal(0, rig.Failed);
    }

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void SaveSucceeded_ReReadThrows_RendersBothUnverifiable_SavedMessage_RaisesChangedOnce_DoesNotThrow(Country c)
    {
        var rig = Open(); rig.Plan.ThrowFromLoad = StoredRedrawLoad;
        Raise(rig, c);                                              // must not throw
        AssertUnreadableViews(rig.Surface.Last!, SettingsCoordinator.CountrySavedUnreadableMessage, japanOffered: true);
        Assert.NotEqual(SettingsCoordinator.CountrySettingsUnreadableMessage, rig.Surface.Last!.StatusMessage);   // saved is NOT presented as a failed save
        Assert.Equal(1, rig.Changed);
        Assert.Equal(0, rig.Failed);
    }

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void SaveSucceeded_ReReadThrows_NoSecondSave_NoPipelineCall(Country c)
    {
        var rig = Open(); rig.Plan.ThrowFromLoad = StoredRedrawLoad;
        Raise(rig, c);
        Assert.Equal(1, rig.Plan.Saves);
        Assert.Equal(0, rig.PipelineSourceCalls());
    }

    [Theory]
    [InlineData(Country.UnitedStates)]
    [InlineData(Country.Japan)]
    public void SaveSucceeded_BothRendersThrow_ClosesSurface_RaisesChangedOnce_NeverFailed(Country c)
    {
        var rig = Open(); rig.Surface.ThrowOnRender = true;
        Raise(rig, c);
        Assert.Equal(1, rig.Surface.CloseCalls);
        Assert.Equal(1, rig.Changed);
        Assert.Equal(0, rig.Failed);
    }

    [Fact]
    public void SaveSucceeded_ChangedSubscriberThrows_DoesNotReachTheCaller_AndIsAttemptedOnce()
    {
        var rig = Open(); rig.Plan.ThrowFromLoad = StoredRedrawLoad;
        int extra = 0;
        rig.Coordinator.CountryChoiceChanged += (_, _) => { extra++; throw new InvalidOperationException("subscriber"); };
        Raise(rig, Country.Japan);
        Assert.Equal(1, extra);
        Assert.Equal(1, rig.Changed);
    }

    // ----- the real window drawn from the unreadable state --------------------------------------------------------------------------

    private static T OnSta<T>(Func<T> body)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() => { try { result = body(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        Assert.Null(failure);
        return result;
    }

    private static object Field(object o, string name) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

    private static SettingsViewState State(string? message, UnitedStatesChoiceView us, JapanChoiceView jp) => new(
        PhoneEnabled: true, EmailEnabled: true, Exceptions: [], MasterKeyUnavailable: false, StatusMessage: message, UnitedStatesChoice: us, JapanChoice: jp);

    [Theory]
    [InlineData(true)]     // the failed-save message
    [InlineData(false)]    // the saved-but-unreadable message
    public void TheRealWindow_UnreadableMessage_ShowsBothTogglesIndeterminateAndDisabled_ThenRestoresBooleanState_WithoutRaisingEvents(bool failedMessage)
    {
        var o = OnSta(() =>
        {
            var window = new SettingsWindow();
            var us = (System.Windows.Controls.CheckBox)Field(window, "_unitedStatesToggle");
            var jp = (System.Windows.Controls.CheckBox)Field(window, "_japanToggle");
            var usNote = (System.Windows.Controls.TextBlock)Field(window, "_unitedStatesNote");
            var jpNote = (System.Windows.Controls.TextBlock)Field(window, "_japanNote");
            int raised = 0;
            ((ISettingsSurface)window).UnitedStatesToggleRequested += (_, _) => raised++;
            ((ISettingsSurface)window).JapanToggleRequested += (_, _) => raised++;

            var unreadableUs = new UnitedStatesChoiceView(false, CountryChoiceState.Unauthenticated, false, UsOptInGate.Unverifiable);
            var unreadableJp = new JapanChoiceView(false, CountryChoiceState.Unauthenticated, false, JpOptInGate.Unverifiable);
            string msg = failedMessage ? SettingsCoordinator.CountrySettingsUnreadableMessage : SettingsCoordinator.CountrySavedUnreadableMessage;
            window.RenderState(State(msg, unreadableUs, unreadableJp));
            var during = (us.IsChecked, jp.IsChecked, us.IsEnabled, jp.IsEnabled, usNote.Text, jpNote.Text, usNote.Visibility, jpNote.Visibility);

            window.RenderState(State(null, new UnitedStatesChoiceView(true, CountryChoiceState.On, true, UsOptInGate.OptedIn), new JapanChoiceView(true, CountryChoiceState.On, true, JpOptInGate.OptedIn)));
            var after = (us.IsChecked, jp.IsChecked, us.IsEnabled, jp.IsEnabled);
            window.Close();
            return (during, after, raised);
        });

        Assert.Null(o.during.Item1);
        Assert.Null(o.during.Item2);
        Assert.False(o.during.Item3);
        Assert.False(o.during.Item4);
        Assert.Contains("cannot be confirmed", o.during.Item5, StringComparison.Ordinal);
        Assert.Contains("cannot be confirmed", o.during.Item6, StringComparison.Ordinal);
        Assert.Equal(System.Windows.Visibility.Visible, o.during.Item7);
        Assert.Equal(System.Windows.Visibility.Visible, o.during.Item8);
        Assert.Equal((true, true, true, true), o.after);
        Assert.Equal(0, o.raised);
    }
}

// ===== source structure: what no runtime test here can observe ==============================================================================

public sealed class JapanReadinessSourceStructureTests
{
    private static string AppSource(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "Privon.App", fileName))) dir = dir.Parent;
        Assert.NotNull(dir);
        string raw = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Privon.App", fileName));
        return string.Join('\n', raw.Replace("\r\n", "\n").Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
    }

    private static string Body(string source, string signature)
    {
        int start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        int end = source.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        Assert.True(end > start, signature);
        return source[source.IndexOf('\n', start)..end];   // the body only, not its own signature
    }

    [Fact]
    public void Bridge_UnsubscribesJapanHandlers_InDisposeAndRollback()
    {
        string s = AppSource("PrivonAppUiBridge.cs");
        Assert.True(CountOf(s, "UnsubscribeCountryChoiceHandlers") >= 3);   // the definition and the two calls
        Assert.True(CountOf(s, "StopJapanReadinessDisplay") >= 3);
        Assert.Contains("CountryChoiceChanged -= OnCountryChoiceChangedForJapan", s, StringComparison.Ordinal);
        Assert.Contains("CountryChoiceSaveFailed -= OnCountryChoiceSaveFailed", s, StringComparison.Ordinal);
    }

    [Fact]
    public void Bridge_JapanRender_DoesNotReferencePipelineOrGateResolutionOrSave()
    {
        string body = Body(AppSource("PrivonAppUiBridge.cs"), "private void RenderJapanReadiness");
        foreach (var forbidden in new[] { "Pipeline", "pipeline", "Resolve(", ".Save", "Detect(", "ReadinessSource" })
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
    }

    [Fact]
    public void Bridge_UsInvalidation_UsesOnlyTheUnknownPresenter()
    {
        string body = Body(AppSource("PrivonAppUiBridge.cs"), "private void InvalidateUsReadinessAfterFailedSave");
        Assert.Contains("UsReadinessPresenter.Unknown()", body, StringComparison.Ordinal);
        foreach (var forbidden in new[] { "Pipeline", "pipeline", ".Save", "Detect(", "_usReadinessSource(" })
            Assert.DoesNotContain(forbidden, body, StringComparison.Ordinal);
    }

    [Fact]
    public void SettingsCoordinator_FailureEvent_IsRaisedOncePerHandler_AfterTheRedraw_AndTheRedrawHelperTouchesNoStoreOrPipeline()
    {
        string s = AppSource("SettingsCoordinator.cs");
        // PRE06-07: one save path, and each country's handler (United States, Japan; 0.4.2: United Kingdom; 0.4.3: Brazil; 0.4.4: India; 0.4.5: Canada; 0.4.6: Australia)
        // goes through it with its own write, so each still announces a failed save once, after the redraw.
        Assert.Equal(1, CountOf(s, "RaiseCountryChoiceSaveFailed();"));
        string save = Body(s, "private void SaveCountry");
        Assert.InRange(save.IndexOf("RaiseCountryChoiceSaveFailed();", StringComparison.Ordinal), save.IndexOf("RenderAfterCountrySave(", StringComparison.Ordinal) + 1, save.Length);
        foreach (var setter in new[] { "SetUnitedStates", "SetJapan", "SetUk", "SetBr", "SetIn", "SetCa", "SetAu" })
            Assert.Equal(1, CountOf(s, $"=> SaveCountry(surface, choices => choices.{setter}(desired));"));
        string helper = Body(s, "private void RenderAfterCountrySave");
        foreach (var forbidden in new[] { "SetUnitedStates", "SetJapan", "SetUk", "SetBr", "SetIn", "SetCa", "SetAu", "Save", "_pipeline", "Detect(" })
            Assert.DoesNotContain(forbidden, helper, StringComparison.Ordinal);
    }

    [Fact]
    public void Tray_JapanItem_HasNoClickHandlerAndNoBalloon()
    {
        string s = AppSource("WinFormsTrayIconSurface.cs");
        Assert.DoesNotContain("_japanReadinessItem.Click", s, StringComparison.Ordinal);
        string body = Body(s, "public void SetJapanReadiness");
        Assert.DoesNotContain("ShowBalloonTip", body, StringComparison.Ordinal);
    }

    [Fact]
    public void JapanReadiness_HasNoStoreWriteKeyResolutionOrPipeline()
    {
        string s = AppSource("JapanReadiness.cs");
        foreach (var forbidden in new[] { "Save(", "Pipeline", "OpenOrCreate", "master.key" })
            Assert.DoesNotContain(forbidden, s, StringComparison.Ordinal);
    }

    private static int CountOf(string s, string needle)
    {
        int n = 0, i = 0;
        while ((i = s.IndexOf(needle, i, StringComparison.Ordinal)) >= 0) { n++; i += needle.Length; }
        return n;
    }
}

// ===== ROUND 2: a NEVER-ENABLED country (default Off) is worded differently from an ENABLED country whose on/off record is damaged (protective fallback On) ================
// The fail-closed activation policy is unchanged; only what the Settings note says changes. Real WPF window on an STA thread, never shown.

public sealed class CountryFallbackWordingTests
{
    private static T OnSta<T>(Func<T> body)
    {
        T result = default!;
        Exception? failure = null;
        var thread = new Thread(() => { try { result = body(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(60)));
        Assert.Null(failure);
        return result;
    }

    private static object Field(object o, string name) => o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(o)!;

    private static (string Us, string Jp) Notes(UnitedStatesChoiceView us, JapanChoiceView jp) => OnSta(() =>
    {
        var window = new SettingsWindow();
        window.RenderState(new SettingsViewState(true, true, [], false, null, UnitedStatesChoice: us, JapanChoice: jp));
        string u = ((System.Windows.Controls.TextBlock)Field(window, "_unitedStatesNote")).Text;
        string j = ((System.Windows.Controls.TextBlock)Field(window, "_japanNote")).Text;
        window.Close();
        return (u, j);
    });

    [Theory]
    [InlineData(CountryChoiceState.Corrupt)]
    [InlineData(CountryChoiceState.Unauthenticated)]
    public void AnEnabledCountryWithADamagedOnOffRecord_IsSaidToStayOnAsAProtectiveFallback_NotToBeTheDefault(CountryChoiceState basis)
    {
        var (us, jp) = Notes(new UnitedStatesChoiceView(true, basis, true, UsOptInGate.OptedIn), new JapanChoiceView(true, basis, true, JpOptInGate.OptedIn));
        foreach (string note in new[] { us, jp })
        {
            Assert.Contains("was enabled earlier", note, StringComparison.Ordinal);
            Assert.Contains("protective fallback", note, StringComparison.Ordinal);
            Assert.Contains("not confirmed as your own choice", note, StringComparison.Ordinal);
            Assert.Contains("Off by default until you enable it", note, StringComparison.Ordinal);
            Assert.DoesNotContain("the default (on) applies", note, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnEnabledCountryWithANewerVersionOnOffRecord_StaysOnAsAProtectiveFallback()
    {
        var (us, jp) = Notes(new UnitedStatesChoiceView(true, CountryChoiceState.UnknownVersion, false, UsOptInGate.OptedIn), new JapanChoiceView(true, CountryChoiceState.UnknownVersion, false, JpOptInGate.OptedIn));
        Assert.Contains("saved by a newer version", us, StringComparison.Ordinal);
        Assert.Contains("protective fallback", us, StringComparison.Ordinal);
        Assert.Contains("saved by a newer version", jp, StringComparison.Ordinal);
        Assert.Contains("protective fallback", jp, StringComparison.Ordinal);
    }

    [Fact]
    public void ANeverEnabledCountry_IsSaidToBeOffByDefault_AndNeverToFallBackOn()
    {
        var (us, jp) = Notes(new UnitedStatesChoiceView(false, CountryChoiceState.Missing, true, UsOptInGate.NotSelected), new JapanChoiceView(false, CountryChoiceState.Missing, true, JpOptInGate.NotSelected));
        Assert.Contains("has not been enabled", us, StringComparison.Ordinal);
        Assert.Contains("has not been enabled", jp, StringComparison.Ordinal);
        Assert.DoesNotContain("protective fallback", us + jp, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnverifiableActivation_StaysOff_ThisIsTheFailClosedPolicyAndIsNotChanged()
    {
        var (us, jp) = Notes(new UnitedStatesChoiceView(false, CountryChoiceState.Missing, true, UsOptInGate.Unverifiable), new JapanChoiceView(false, CountryChoiceState.Missing, true, JpOptInGate.Unverifiable));
        Assert.Contains("could not be verified, so U.S. detection is off", us, StringComparison.Ordinal);
        Assert.Contains("could not be verified, so Japan detection is off", jp, StringComparison.Ordinal);
        Assert.DoesNotContain("protective fallback", us + jp, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutTheOptInLayer_TheLegacyU_S_Wording_IsUnchanged()
    {
        var (us, _) = Notes(new UnitedStatesChoiceView(true, CountryChoiceState.Corrupt, true), new JapanChoiceView(false, CountryChoiceState.Missing, true, JpOptInGate.NotSelected));
        Assert.Equal("The saved country setting could not be verified, so the default (on) applies.", us);
    }
}

// ===== ROUND 2: the README states what the code does (source-text checks; the code behavior itself is pinned by the existing tests named in each comment) ====================

public sealed class ReadmeContractTests
{
    private static string Read(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, name))) dir = dir.Parent;
        Assert.NotNull(dir);
        return File.ReadAllText(Path.Combine(dir!.FullName, name)).Replace("\r\n", "\n").Replace("\n  ", " ").Replace("\n", " ");
    }

    [Fact]
    public void TheDecisionFallback_IsDescribedAsRequiringAFreshProofOfTheSameCopy_AndOffersNothingWhileTheClipboardIsStillBusy()
    {
        // behavior pinned by O3AutoProtectCoordinatorTests.R5_the_fallback_is_never_offered_when_the_copy_is_not_provably_the_same (re-read Busy variant)
        string en = Read("README.md");
        Assert.Contains("is a fresh read of the clipboard after the last retry", en, StringComparison.Ordinal);
        Assert.Contains("still busy at that moment", en, StringComparison.Ordinal);
        Assert.Contains("nothing is offered", en, StringComparison.Ordinal);
        Assert.DoesNotContain("(for example the clipboard stayed busy)", en, StringComparison.Ordinal);
        string ko = Read("README.ko.md");
        Assert.Contains("새로 읽는 것", ko, StringComparison.Ordinal);
        Assert.Contains("아무것도 제안하지 않고", ko, StringComparison.Ordinal);
    }

    [Fact]
    public void TheClaudeTarget_IsDescribedByItsTwoForms_WithWhatWasObservedAndWhatWasNot()
    {
        // behavior pinned by TargetGate: both forms need a Trusted signature of "Anthropic, PBC" and, from 0.4.8, the desktop application's product name; the unpackaged form
        // has no package identity, the packaged form needs the exact package family name (DesktopTargetIdentityMatrixTests). Until 0.4.7 this contract said "non-packaged only"; 0.4.8 changed the behaviour on the Controller's approval.
        string en = Read("README.md");
        Assert.Contains("non-MSIX", en, StringComparison.Ordinal);
        Assert.Contains("Anthropic, PBC", en, StringComparison.Ordinal);
        Assert.Contains("In v0.4.7-beta and earlier a Claude Desktop installed as an MSIX package is not accepted", en, StringComparison.Ordinal);
        Assert.Contains("MSIX package also needs its exact package family name", en, StringComparison.Ordinal);
        Assert.Contains("The Claude Code command line, signed by", en, StringComparison.Ordinal);
        Assert.Contains("observed on a real machine for the v0.4.8-beta candidate, in both forms", en, StringComparison.Ordinal);
        Assert.Contains("**not verified** with country-pack values", en, StringComparison.Ordinal);
        string ko = Read("README.ko.md");
        Assert.Contains("Anthropic, PBC", ko, StringComparison.Ordinal);
        Assert.Contains("v0.4.7-beta 이하에서는 MSIX 패키지로 설치된 Claude Desktop을 허용하지 않습니다", ko, StringComparison.Ordinal);
        Assert.Contains("MSIX 패키지는 정확한 패키지 패밀리", ko, StringComparison.Ordinal);
        Assert.Contains("Claude Code 명령줄은 두 형태 모두에서 대상이 아닙니다", ko, StringComparison.Ordinal);
        Assert.Contains("v0.4.8-beta 후보로 두 형태를 실제 기기에서 관찰했고", ko, StringComparison.Ordinal);
        Assert.Contains("**검증하지 않았습니다**", ko, StringComparison.Ordinal);
    }

    [Fact]
    public void TheSecretCategory_IsDescribedAsKeyNameBased_AndBareVendorKeysAreSaidNotToBeDetected()
    {
        // behavior pinned by the SecretDetector design (a recognized key name or Authorization/Bearer is a hard prerequisite; no vendor-prefix guessing)
        string en = Read("README.md");
        Assert.Contains("next to a recognized key name", en, StringComparison.Ordinal);
        Assert.Contains("is **not** detected", en, StringComparison.Ordinal);
        string ko = Read("README.ko.md");
        Assert.Contains("탐지하지 **않습니다**", ko, StringComparison.Ordinal);
    }
}
