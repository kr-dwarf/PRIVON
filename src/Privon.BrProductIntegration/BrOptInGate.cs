using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.BrProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: The shipped product's EXPLICIT OPT-IN gate for the BRAZIL pack (0.4.3), independent of the United States, Japan and United Kingdom packs: the layer above
//       Brazil's own ON/OFF choice that says whether the user has ever explicitly turned Brazil detection on, and the owner that serves a pipeline accordingly.
// TRUTH: Same shape as UkOptInGate, deliberately. Before a Brazil activation exists the owner returns EXACTLY what the UK owner returns (which itself is what the Japan
//        and U.S. owners return until those packs are activated), and no Brazil detector is constructed. That is NOT an "authenticated OFF": the Brazil country setting
//        is never consulted and never written. Only an INTACT, user-action activation record opens the gate; from then on only an intact authenticated Off stops the pack;
//        Missing / Corrupt / Unauthenticated / UnknownVersion keep it running -- FAIL_TOWARD_PROTECTION. An activation record that cannot be verified keeps Brazil OFF and
//        is reported as "cannot be verified" -- never as ON. Brazil needs no authority data, so there is no "Unavailable" gate.
// FROZEN: The four packs are independent. The pipeline for a combination is a pure function of the four (gate, observation) pairs and is rebuilt only when that key changes.
// DO_NOT: Map "never selected" or "cannot be verified" to CountrySettingObservation.AuthenticatedOff, write a choice or an activation from here, activate on a default,
//         serve a Brazil pipeline before an intact activation, or touch the Korean / Global / U.S. / Japan / UK detectors.
// NAVIGATE: UkGatedOptInOwner (the layer this composes on), PrivonLocalStore.LoadCountryActivation / SaveCountryActivation (country id "Brazil"),
//           PrivonApp CountryChoiceService (the only writer, from a Settings user action).
//           LayeredCountryPipeline (how the gates and choices below are read, and how the pipeline is composed and kept).

public enum BrOptInGate
{
    NotSelected = 0,

    Unverifiable,

    OptedIn,
}

public static class BrOptInGateRules
{
    public static BrOptInGate Resolve(CountryChoiceState activation) => activation switch
    {
        CountryChoiceState.On => BrOptInGate.OptedIn,
        CountryChoiceState.Missing => BrOptInGate.NotSelected,
        _ => BrOptInGate.Unverifiable,   // Corrupt / Unauthenticated / UnknownVersion -- and an Off, which an activation record never holds
    };
}

public interface IBrActivationSource
{
    CountryChoiceState Read();
}

public sealed class StoreBackedBrActivationSource : IBrActivationSource
{
    public const string CountryId = "Brazil";

    private readonly PrivonLocalStore _store;

    public StoreBackedBrActivationSource(PrivonLocalStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CountryChoiceState Read() => _store.LoadCountryActivation(CountryId).State;
}

public static class BrPackScope
{
    public static CountryPackScope Create(CountrySettingObservation setting) =>
        new(CountryPack.Brazil, setting, BrIntegrationCandidates.DetectorIds, []);
}

public sealed class BrGatedOptInOwner : IDisposable
{
    private readonly LayeredCountryPipeline _layers;
    private readonly IBrActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private int _disposed;

    private BrGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice,
        IBrActivationSource activation, PrivonLocalStore? store)
    {
        _layers = new LayeredCountryPipeline(
            us,
            usChoice,
            [
                LowerCountryPack.Japan(jp, jpChoice),
                UkGatedOptInOwner.AsLowerPack(uk, ukChoice)
            ],
            brChoice,
            BrIntegrationCandidates.CreateDetectors,
            BrPackScope.Create,
            "brObservation");
        _activation = activation;
        _store = store;
    }

    public static BrGatedOptInOwner CreateProduction(
        PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new BrGatedOptInOwner(
            us,
            jp,
            uk,
            new StoreBackedCountrySettingSource(store),
            new StoreBackedCountrySettingSource(store, CountryPack.Japan),
            new StoreBackedCountrySettingSource(store, CountryPack.UnitedKingdom),
            new StoreBackedCountrySettingSource(store, CountryPack.Brazil),
            new StoreBackedBrActivationSource(store),
            store);
    }

    public static BrGatedOptInOwner Create(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice,
        IBrActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(brChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new BrGatedOptInOwner(us, jp, uk, usChoice, jpChoice, ukChoice, brChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => _layers.BuildCount;

    public BrOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: Brazil stays off, everything else keeps running
        return BrOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline() => CurrentGate() == BrOptInGate.OptedIn ? _layers.Current() : _layers.Below();

    /// <summary>How the packs above this one compose it.</summary>
    public static LowerCountryPack AsLowerPack(BrGatedOptInOwner? owner, ICountrySettingSource choice) => new(
        () => owner is not null && owner.CurrentGate() == BrOptInGate.OptedIn,
        choice,
        BrIntegrationCandidates.CreateDetectors,
        BrPackScope.Create,
        owner is null ? null : owner.CurrentPipeline);

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
