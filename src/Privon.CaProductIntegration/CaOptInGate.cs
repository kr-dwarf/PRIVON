using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.CaProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: The shipped product's EXPLICIT OPT-IN gate for the CANADA pack (0.4.5), independent of the United States, Japan, United Kingdom, Brazil and India packs: the layer above
//       Canada's own ON/OFF choice that says whether the user has ever explicitly turned Canada detection on, and the owner that serves a pipeline accordingly.
// TRUTH: Same shape as InOptInGate, deliberately. Before a Canada activation exists the owner returns EXACTLY what the India owner returns (which itself is what the lower owners
//        return until those packs are activated), and no Canada detector is constructed. The choice record is never consulted and never written. Only an INTACT, user-action
//        activation record opens the gate; from then on only an intact authenticated Off stops the pack; Missing / Corrupt / Unauthenticated / UnknownVersion keep it running --
//        FAIL_TOWARD_PROTECTION. An activation record that cannot be verified keeps Canada OFF and is reported as "cannot be verified" -- never as ON. Canada needs no authority
//        data that can be unavailable (its area-code list is compiled in), so there is no "Unavailable" gate.
// FROZEN: The six packs are independent. The pipeline for a combination is a pure function of the six (gate, observation) pairs and is rebuilt only when that key changes.
// DO_NOT: Map "never selected" or "cannot be verified" to CountrySettingObservation.AuthenticatedOff, write a choice or an activation from here, activate on a default,
//         serve a Canada pipeline before an intact activation, or touch the Korean / Global / U.S. / Japan / UK / Brazil / India detectors.
// NAVIGATE: InGatedOptInOwner (the layer this composes on), PrivonLocalStore.LoadCountryActivation / SaveCountryActivation (country id "Canada"),
//           PrivonApp CountryChoiceService (the only writer, from a Settings user action).
//           LayeredCountryPipeline (how the gates and choices below are read, and how the pipeline is composed and kept).

public enum CaOptInGate
{
    NotSelected = 0,

    Unverifiable,

    OptedIn,
}

public static class CaOptInGateRules
{
    public static CaOptInGate Resolve(CountryChoiceState activation) => activation switch
    {
        CountryChoiceState.On => CaOptInGate.OptedIn,
        CountryChoiceState.Missing => CaOptInGate.NotSelected,
        _ => CaOptInGate.Unverifiable,   // Corrupt / Unauthenticated / UnknownVersion -- and an Off, which an activation record never holds
    };
}

public interface ICaActivationSource
{
    CountryChoiceState Read();
}

public sealed class StoreBackedCaActivationSource : ICaActivationSource
{
    public const string CountryId = "Canada";

    private readonly PrivonLocalStore _store;

    public StoreBackedCaActivationSource(PrivonLocalStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CountryChoiceState Read() => _store.LoadCountryActivation(CountryId).State;
}

public static class CaPackScope
{
    public static CountryPackScope Create(CountrySettingObservation setting) =>
        new(CountryPack.Canada, setting, CaIntegrationCandidates.DetectorIds, []);
}

public sealed class CaGatedOptInOwner : IDisposable
{
    private readonly LayeredCountryPipeline _layers;
    private readonly ICaActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private int _disposed;

    private CaGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, ICountrySettingSource caChoice,
        ICaActivationSource activation, PrivonLocalStore? store)
    {
        _layers = new LayeredCountryPipeline(
            us,
            usChoice,
            [
                LowerCountryPack.Japan(jp, jpChoice),
                UkGatedOptInOwner.AsLowerPack(uk, ukChoice),
                BrGatedOptInOwner.AsLowerPack(br, brChoice),
                InGatedOptInOwner.AsLowerPack(@in, inChoice)
            ],
            caChoice,
            CaIntegrationCandidates.CreateDetectors,
            CaPackScope.Create,
            "caObservation");
        _activation = activation;
        _store = store;
    }

    public static CaGatedOptInOwner CreateProduction(
        PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new CaGatedOptInOwner(
            us,
            jp,
            uk,
            br,
            @in,
            new StoreBackedCountrySettingSource(store),
            new StoreBackedCountrySettingSource(store, CountryPack.Japan),
            new StoreBackedCountrySettingSource(store, CountryPack.UnitedKingdom),
            new StoreBackedCountrySettingSource(store, CountryPack.Brazil),
            new StoreBackedCountrySettingSource(store, CountryPack.India),
            new StoreBackedCountrySettingSource(store, CountryPack.Canada),
            new StoreBackedCaActivationSource(store),
            store);
    }

    public static CaGatedOptInOwner Create(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, ICountrySettingSource caChoice,
        ICaActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(brChoice);
        ArgumentNullException.ThrowIfNull(inChoice);
        ArgumentNullException.ThrowIfNull(caChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new CaGatedOptInOwner(us, jp, uk, br, @in, usChoice, jpChoice, ukChoice, brChoice, inChoice, caChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => _layers.BuildCount;

    public CaOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: Canada stays off, everything else keeps running
        return CaOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline() => CurrentGate() == CaOptInGate.OptedIn ? _layers.Current() : _layers.Below();

    /// <summary>How the packs above this one compose it.</summary>
    public static LowerCountryPack AsLowerPack(CaGatedOptInOwner? owner, ICountrySettingSource choice) => new(
        () => owner is not null && owner.CurrentGate() == CaOptInGate.OptedIn,
        choice,
        CaIntegrationCandidates.CreateDetectors,
        CaPackScope.Create,
        owner is null ? null : owner.CurrentPipeline);

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
