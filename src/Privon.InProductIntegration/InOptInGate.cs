using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.InProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: The shipped product's EXPLICIT OPT-IN gate for the INDIA pack (0.4.4), independent of the United States, Japan, United Kingdom and Brazil packs: the layer above
//       India's own ON/OFF choice that says whether the user has ever explicitly turned India detection on, and the owner that serves a pipeline accordingly.
// TRUTH: Same shape as BrOptInGate, deliberately. Before an India activation exists the owner returns EXACTLY what the Brazil owner returns (which itself is what the lower owners return until those packs are activated), and no India detector is constructed. That is NOT an "authenticated OFF": the India country setting
//        is never consulted and never written. Only an INTACT, user-action activation record opens the gate; from then on only an intact authenticated Off stops the pack;
//        Missing / Corrupt / Unauthenticated / UnknownVersion keep it running -- FAIL_TOWARD_PROTECTION. An activation record that cannot be verified keeps India OFF and
//        is reported as "cannot be verified" -- never as ON. India needs no authority data, so there is no "Unavailable" gate.
// FROZEN: The five packs are independent. The pipeline for a combination is a pure function of the five (gate, observation) pairs and is rebuilt only when that key changes.
// DO_NOT: Map "never selected" or "cannot be verified" to CountrySettingObservation.AuthenticatedOff, write a choice or an activation from here, activate on a default,
//         serve an India pipeline before an intact activation, or touch the Korean / Global / U.S. / Japan / UK / Brazil detectors.
// NAVIGATE: BrGatedOptInOwner (the layer this composes on), PrivonLocalStore.LoadCountryActivation / SaveCountryActivation (country id "India"),
//           PrivonApp CountryChoiceService (the only writer, from a Settings user action).
//           LayeredCountryPipeline (how the gates and choices below are read, and how the pipeline is composed and kept).

public enum InOptInGate
{
    NotSelected = 0,

    Unverifiable,

    OptedIn,
}

public static class InOptInGateRules
{
    public static InOptInGate Resolve(CountryChoiceState activation) => activation switch
    {
        CountryChoiceState.On => InOptInGate.OptedIn,
        CountryChoiceState.Missing => InOptInGate.NotSelected,
        _ => InOptInGate.Unverifiable,   // Corrupt / Unauthenticated / UnknownVersion -- and an Off, which an activation record never holds
    };
}

public interface IInActivationSource
{
    CountryChoiceState Read();
}

public sealed class StoreBackedInActivationSource : IInActivationSource
{
    public const string CountryId = "India";

    private readonly PrivonLocalStore _store;

    public StoreBackedInActivationSource(PrivonLocalStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CountryChoiceState Read() => _store.LoadCountryActivation(CountryId).State;
}

public static class InPackScope
{
    public static CountryPackScope Create(CountrySettingObservation setting) =>
        new(CountryPack.India, setting, InIntegrationCandidates.DetectorIds, []);
}

public sealed class InGatedOptInOwner : IDisposable
{
    private readonly LayeredCountryPipeline _layers;
    private readonly IInActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private int _disposed;

    private InGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice,
        IInActivationSource activation, PrivonLocalStore? store)
    {
        _layers = new LayeredCountryPipeline(
            us,
            usChoice,
            [
                LowerCountryPack.Japan(jp, jpChoice),
                UkGatedOptInOwner.AsLowerPack(uk, ukChoice),
                BrGatedOptInOwner.AsLowerPack(br, brChoice)
            ],
            inChoice,
            InIntegrationCandidates.CreateDetectors,
            InPackScope.Create,
            "inObservation");
        _activation = activation;
        _store = store;
    }

    public static InGatedOptInOwner CreateProduction(
        PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new InGatedOptInOwner(
            us,
            jp,
            uk,
            br,
            new StoreBackedCountrySettingSource(store),
            new StoreBackedCountrySettingSource(store, CountryPack.Japan),
            new StoreBackedCountrySettingSource(store, CountryPack.UnitedKingdom),
            new StoreBackedCountrySettingSource(store, CountryPack.Brazil),
            new StoreBackedCountrySettingSource(store, CountryPack.India),
            new StoreBackedInActivationSource(store),
            store);
    }

    public static InGatedOptInOwner Create(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice,
        IInActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(brChoice);
        ArgumentNullException.ThrowIfNull(inChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new InGatedOptInOwner(us, jp, uk, br, usChoice, jpChoice, ukChoice, brChoice, inChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => _layers.BuildCount;

    public InOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: India stays off, everything else keeps running
        return InOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline() => CurrentGate() == InOptInGate.OptedIn ? _layers.Current() : _layers.Below();

    /// <summary>How the packs above this one compose it.</summary>
    public static LowerCountryPack AsLowerPack(InGatedOptInOwner? owner, ICountrySettingSource choice) => new(
        () => owner is not null && owner.CurrentGate() == InOptInGate.OptedIn,
        choice,
        InIntegrationCandidates.CreateDetectors,
        InPackScope.Create,
        owner is null ? null : owner.CurrentPipeline);

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
