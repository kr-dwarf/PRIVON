using Privon.Detection;
using Privon.Detection.Family;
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
    private readonly record struct Key(
        bool UsActive, CountrySettingObservation? UsObservation, bool JpActive, CountrySettingObservation? JpObservation,
        bool UkActive, CountrySettingObservation? UkObservation, CountrySettingObservation BrObservation);

    private readonly UsGatedOptInOwner? _us;
    private readonly JpGatedOptInOwner? _jp;
    private readonly UkGatedOptInOwner? _uk;
    private readonly ICountrySettingSource _usChoice;
    private readonly ICountrySettingSource _jpChoice;
    private readonly ICountrySettingSource _ukChoice;
    private readonly ICountrySettingSource _brChoice;
    private readonly IBrActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private readonly object _gate = new();
    private (Key Key, DetectionPipeline Pipeline)? _cached;
    private DetectionPipeline? _shipped;
    private int _disposed;
    private int _buildCount;

    private BrGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, ICountrySettingSource usChoice, ICountrySettingSource jpChoice,
        ICountrySettingSource ukChoice, ICountrySettingSource brChoice, IBrActivationSource activation, PrivonLocalStore? store)
    {
        _us = us;
        _jp = jp;
        _uk = uk;
        _usChoice = usChoice;
        _jpChoice = jpChoice;
        _ukChoice = ukChoice;
        _brChoice = brChoice;
        _activation = activation;
        _store = store;
    }

    public static BrGatedOptInOwner CreateProduction(PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk)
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
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, ICountrySettingSource usChoice, ICountrySettingSource jpChoice,
        ICountrySettingSource ukChoice, ICountrySettingSource brChoice, IBrActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(brChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new BrGatedOptInOwner(us, jp, uk, usChoice, jpChoice, ukChoice, brChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => Volatile.Read(ref _buildCount);

    public BrOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: Brazil stays off, everything else keeps running
        return BrOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline()
    {
        if (CurrentGate() != BrOptInGate.OptedIn) return WithoutBrazil();

        bool usActive = _us is not null && _us.CurrentGate() == UsOptInGate.OptedIn;
        bool jpActive = _jp is not null && _jp.CurrentGate() == JpOptInGate.OptedIn;
        bool ukActive = _uk is not null && _uk.CurrentGate() == UkOptInGate.OptedIn;
        CountrySettingObservation? usObservation = usActive ? _usChoice.Read() : null;     // a throw is "cannot tell": the scan fails, as in the other hosts
        CountrySettingObservation? jpObservation = jpActive ? _jpChoice.Read() : null;
        CountrySettingObservation? ukObservation = ukActive ? _ukChoice.Read() : null;
        var brObservation = _brChoice.Read();
        if (!Enum.IsDefined(brObservation) || !Defined(usObservation) || !Defined(jpObservation) || !Defined(ukObservation))
        {
            throw new ArgumentOutOfRangeException(nameof(brObservation), "The country setting observation is undefined.");
        }

        var key = new Key(usActive, usObservation, jpActive, jpObservation, ukActive, ukObservation, brObservation);
        lock (_gate)
        {
            if (_cached is { } cached && cached.Key == key) return cached.Pipeline;

            _cached = null;   // the pipeline for any other combination is never served again
            var pipeline = Build(key);
            _cached = (key, pipeline);
            Interlocked.Increment(ref _buildCount);
            return pipeline;
        }
    }

    private static bool Defined(CountrySettingObservation? observation) => observation is not { } value || Enum.IsDefined(value);

    // Exactly what the shipped product serves when Brazil is not activated: the pipeline of the layer below, or the shipped default.
    private DetectionPipeline WithoutBrazil()
    {
        if (_uk is not null) return _uk.CurrentPipeline();
        if (_jp is not null) return _jp.CurrentPipeline();
        if (_us is not null) return _us.CurrentPipeline();
        lock (_gate) return _shipped ??= DetectionPipeline.CreateDefault();
    }

    private static DetectionPipeline Build(Key key)
    {
        var scopes = new List<CountryPackScope>();
        var detectors = new List<IDetector>(UsOptInOwner.ShippedDetectors());
        if (key.JpActive)
        {
            detectors.AddRange(JpIntegrationCandidates.CreateDetectors());
            scopes.Add(JpPackScope.Create(key.JpObservation!.Value));
        }

        if (key.UkActive)
        {
            detectors.AddRange(UkIntegrationCandidates.CreateDetectors());
            scopes.Add(UkPackScope.Create(key.UkObservation!.Value));
        }

        detectors.AddRange(BrIntegrationCandidates.CreateDetectors());
        scopes.Add(BrPackScope.Create(key.BrObservation));

        if (key.UsActive)
        {
            // The U.S. pack is active too: the very composer the U.S. owner uses, with the other active packs' detectors and scopes added to it.
            return UsOptInPipeline.CreateWithRegistry(
                additionalDetectors: detectors,
                unitedStatesSetting: key.UsObservation,
                authority: UsAuthoritySet.Production,
                additionalScopes: scopes).Pipeline;
        }

        var registry = DetectorRegistry.Create(detectors);
        return new DetectionPipeline(registry, new EmptyDetectorFamilyArbiterProvider(), [], scopes);
    }

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
