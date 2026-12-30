using Privon.Detection;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UsProductIntegration;

namespace Privon.UkProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: The shipped product's EXPLICIT OPT-IN gate for the UNITED KINGDOM pack (0.4.2), independent of the United States and Japan packs: the layer above the UK's own
//       ON/OFF choice that says whether the user has ever explicitly turned UK detection on, and the owner that serves a pipeline accordingly.
// TRUTH: Same shape as UsOptInGate / JpOptInGate, deliberately. Before a UK activation exists the owner returns EXACTLY what the Japan owner returns (which itself is
//        what the U.S. owner returns until Japan is activated: the shipped Korean + Global pipeline, plus whatever the user activated), and no UK detector is
//        constructed. That is NOT an "authenticated OFF": the UK country setting is never consulted and never written. Only an INTACT, user-action activation record
//        opens the gate; from then on the same per-country choice contract the other packs follow governs (only an intact authenticated Off stops the pack; Missing /
//        Corrupt / Unauthenticated / UnknownVersion keep it running -- FAIL_TOWARD_PROTECTION). An activation record that cannot be verified keeps the UK OFF and is
//        reported as "cannot be verified" -- never as ON. The UK needs no authority data, so there is no "Unavailable" gate.
// FROZEN: The three packs are independent. UK ON/OFF never changes what the U.S. or Japan pack does and vice versa. The pipeline for a combination is a pure function of
//         (U.S. gate + observation, Japan gate + observation, UK observation) and is rebuilt only when that key changes.
// DO_NOT: Map "never selected" or "cannot be verified" to CountrySettingObservation.AuthenticatedOff, write a choice or an activation from here, activate on a default,
//         serve a UK pipeline before an intact activation, or touch the Korean / Global / U.S. / Japan detectors.
// NAVIGATE: JpGatedOptInOwner and UsGatedOptInOwner (the layers this composes on), PrivonLocalStore.LoadCountryActivation / SaveCountryActivation (country id
//           "UnitedKingdom"), PrivonApp CountryChoiceService (the only writer, from a Settings user action).
//           LayeredCountryPipeline (how the gates and choices below are read, and how the pipeline is composed and kept).

public enum UkOptInGate
{
    NotSelected = 0,

    Unverifiable,

    OptedIn,
}

public static class UkOptInGateRules
{
    public static UkOptInGate Resolve(CountryChoiceState activation) => activation switch
    {
        CountryChoiceState.On => UkOptInGate.OptedIn,
        CountryChoiceState.Missing => UkOptInGate.NotSelected,
        _ => UkOptInGate.Unverifiable,   // Corrupt / Unauthenticated / UnknownVersion -- and an Off, which an activation record never holds
    };
}

public interface IUkActivationSource
{
    CountryChoiceState Read();
}

public sealed class StoreBackedUkActivationSource : IUkActivationSource
{
    public const string CountryId = "UnitedKingdom";

    private readonly PrivonLocalStore _store;

    public StoreBackedUkActivationSource(PrivonLocalStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CountryChoiceState Read() => _store.LoadCountryActivation(CountryId).State;
}

public static class UkPackScope
{
    public static CountryPackScope Create(CountrySettingObservation setting) =>
        new(CountryPack.UnitedKingdom, setting, UkIntegrationCandidates.DetectorIds, []);
}

public sealed class UkGatedOptInOwner : IDisposable
{
    private readonly LayeredCountryPipeline _layers;
    private readonly IUkActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private int _disposed;

    private UkGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice,
        IUkActivationSource activation, PrivonLocalStore? store)
    {
        _layers = new LayeredCountryPipeline(
            us,
            usChoice,
            [
                LowerCountryPack.Japan(jp, jpChoice)
            ],
            ukChoice,
            UkIntegrationCandidates.CreateDetectors,
            UkPackScope.Create,
            "ukObservation");
        _activation = activation;
        _store = store;
    }

    public static UkGatedOptInOwner CreateProduction(
        PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new UkGatedOptInOwner(
            us,
            jp,
            new StoreBackedCountrySettingSource(store),
            new StoreBackedCountrySettingSource(store, CountryPack.Japan),
            new StoreBackedCountrySettingSource(store, CountryPack.UnitedKingdom),
            new StoreBackedUkActivationSource(store),
            store);
    }

    public static UkGatedOptInOwner Create(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice,
        IUkActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new UkGatedOptInOwner(us, jp, usChoice, jpChoice, ukChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => _layers.BuildCount;

    public UkOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: the United Kingdom stays off, everything else keeps running
        return UkOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline() => CurrentGate() == UkOptInGate.OptedIn ? _layers.Current() : _layers.Below();

    /// <summary>How the packs above this one compose it.</summary>
    public static LowerCountryPack AsLowerPack(UkGatedOptInOwner? owner, ICountrySettingSource choice) => new(
        () => owner is not null && owner.CurrentGate() == UkOptInGate.OptedIn,
        choice,
        UkIntegrationCandidates.CreateDetectors,
        UkPackScope.Create,
        owner is null ? null : owner.CurrentPipeline);

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
