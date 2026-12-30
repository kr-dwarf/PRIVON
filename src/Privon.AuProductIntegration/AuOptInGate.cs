using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.AuProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: The shipped product's EXPLICIT OPT-IN gate for the AUSTRALIA pack (0.4.6), independent of the United States, Japan, United Kingdom, Brazil, India and Canada packs: the layer above
//       Australia's own ON/OFF choice that says whether the user has ever explicitly turned Australia detection on, and the owner that serves a pipeline accordingly.
// TRUTH: Same shape as CaOptInGate, deliberately. Before an Australia activation exists the owner returns EXACTLY what the Canada owner returns (which itself is what the lower owners
//        return until those packs are activated), and no Australia detector is constructed. The choice record is never consulted and never written. Only an INTACT, user-action
//        activation record opens the gate; from then on only an intact authenticated Off stops the pack; Missing / Corrupt / Unauthenticated / UnknownVersion keep it running --
//        FAIL_TOWARD_PROTECTION. An activation record that cannot be verified keeps Australia OFF and is reported as "cannot be verified" -- never as ON. Australia needs no authority
//        data that can be unavailable (its area-code list is compiled in), so there is no "Unavailable" gate.
// FROZEN: The seven packs are independent. The pipeline for a combination is a pure function of the seven (gate, observation) pairs and is rebuilt only when that key changes.
// DO_NOT: Map "never selected" or "cannot be verified" to CountrySettingObservation.AuthenticatedOff, write a choice or an activation from here, activate on a default,
//         serve an Australia pipeline before an intact activation, or touch the Korean / Global / U.S. / Japan / UK / Brazil / India / Canada detectors.
// NAVIGATE: CaGatedOptInOwner (the layer this composes on), PrivonLocalStore.LoadCountryActivation / SaveCountryActivation (country id "Australia"),
//           PrivonApp CountryChoiceService (the only writer, from a Settings user action).
//           LayeredCountryPipeline (how the gates and choices below are read, and how the pipeline is composed and kept).

public enum AuOptInGate
{
    NotSelected = 0,

    Unverifiable,

    OptedIn,
}

public static class AuOptInGateRules
{
    public static AuOptInGate Resolve(CountryChoiceState activation) => activation switch
    {
        CountryChoiceState.On => AuOptInGate.OptedIn,
        CountryChoiceState.Missing => AuOptInGate.NotSelected,
        _ => AuOptInGate.Unverifiable,   // Corrupt / Unauthenticated / UnknownVersion -- and an Off, which an activation record never holds
    };
}

public interface IAuActivationSource
{
    CountryChoiceState Read();
}

public sealed class StoreBackedAuActivationSource : IAuActivationSource
{
    public const string CountryId = "Australia";

    private readonly PrivonLocalStore _store;

    public StoreBackedAuActivationSource(PrivonLocalStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CountryChoiceState Read() => _store.LoadCountryActivation(CountryId).State;
}

public static class AuPackScope
{
    public static CountryPackScope Create(CountrySettingObservation setting) =>
        new(CountryPack.Australia, setting, AuIntegrationCandidates.DetectorIds, []);
}

public sealed class AuGatedOptInOwner : IDisposable
{
    private readonly LayeredCountryPipeline _layers;
    private readonly IAuActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private int _disposed;

    private AuGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in, CaGatedOptInOwner? ca,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, ICountrySettingSource caChoice, ICountrySettingSource auChoice,
        IAuActivationSource activation, PrivonLocalStore? store)
    {
        _layers = new LayeredCountryPipeline(
            us,
            usChoice,
            [
                LowerCountryPack.Japan(jp, jpChoice),
                UkGatedOptInOwner.AsLowerPack(uk, ukChoice),
                BrGatedOptInOwner.AsLowerPack(br, brChoice),
                InGatedOptInOwner.AsLowerPack(@in, inChoice),
                CaGatedOptInOwner.AsLowerPack(ca, caChoice)
            ],
            auChoice,
            AuIntegrationCandidates.CreateDetectors,
            AuPackScope.Create,
            "auObservation");
        _activation = activation;
        _store = store;
    }

    public static AuGatedOptInOwner CreateProduction(
        PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in, CaGatedOptInOwner? ca)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new AuGatedOptInOwner(
            us,
            jp,
            uk,
            br,
            @in,
            ca,
            new StoreBackedCountrySettingSource(store),
            new StoreBackedCountrySettingSource(store, CountryPack.Japan),
            new StoreBackedCountrySettingSource(store, CountryPack.UnitedKingdom),
            new StoreBackedCountrySettingSource(store, CountryPack.Brazil),
            new StoreBackedCountrySettingSource(store, CountryPack.India),
            new StoreBackedCountrySettingSource(store, CountryPack.Canada),
            new StoreBackedCountrySettingSource(store, CountryPack.Australia),
            new StoreBackedAuActivationSource(store),
            store);
    }

    public static AuGatedOptInOwner Create(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in, CaGatedOptInOwner? ca,
        ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, ICountrySettingSource caChoice, ICountrySettingSource auChoice,
        IAuActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(brChoice);
        ArgumentNullException.ThrowIfNull(inChoice);
        ArgumentNullException.ThrowIfNull(caChoice);
        ArgumentNullException.ThrowIfNull(auChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new AuGatedOptInOwner(us, jp, uk, br, @in, ca, usChoice, jpChoice, ukChoice, brChoice, inChoice, caChoice, auChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => _layers.BuildCount;

    public AuOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: Australia stays off, everything else keeps running
        return AuOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline() => CurrentGate() == AuOptInGate.OptedIn ? _layers.Current() : _layers.Below();

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
