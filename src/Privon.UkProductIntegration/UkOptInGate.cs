using Privon.Detection;
using Privon.Detection.Family;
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
    private readonly record struct Key(
        bool UsActive, CountrySettingObservation? UsObservation, bool JpActive, CountrySettingObservation? JpObservation, CountrySettingObservation UkObservation);

    private readonly UsGatedOptInOwner? _us;
    private readonly JpGatedOptInOwner? _jp;
    private readonly ICountrySettingSource _usChoice;
    private readonly ICountrySettingSource _jpChoice;
    private readonly ICountrySettingSource _ukChoice;
    private readonly IUkActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private readonly object _gate = new();
    private (Key Key, DetectionPipeline Pipeline)? _cached;
    private DetectionPipeline? _shipped;
    private int _disposed;
    private int _buildCount;

    private UkGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice,
        IUkActivationSource activation, PrivonLocalStore? store)
    {
        _us = us;
        _jp = jp;
        _usChoice = usChoice;
        _jpChoice = jpChoice;
        _ukChoice = ukChoice;
        _activation = activation;
        _store = store;
    }

    public static UkGatedOptInOwner CreateProduction(PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp)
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
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, ICountrySettingSource usChoice, ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, IUkActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(ukChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new UkGatedOptInOwner(us, jp, usChoice, jpChoice, ukChoice, activation, store: null);
    }

    public PrivonLocalStore? Store => _store;

    public int BuildCount => Volatile.Read(ref _buildCount);

    public UkOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: the UK stays off, everything else keeps running
        return UkOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline()
    {
        if (CurrentGate() != UkOptInGate.OptedIn) return WithoutUk();

        bool usActive = _us is not null && _us.CurrentGate() == UsOptInGate.OptedIn;
        bool jpActive = _jp is not null && _jp.CurrentGate() == JpOptInGate.OptedIn;
        CountrySettingObservation? usObservation = usActive ? _usChoice.Read() : null;     // a throw is "cannot tell": the scan fails, as in the other hosts
        CountrySettingObservation? jpObservation = jpActive ? _jpChoice.Read() : null;
        var ukObservation = _ukChoice.Read();
        if (!Enum.IsDefined(ukObservation) || (usObservation is { } u && !Enum.IsDefined(u)) || (jpObservation is { } j && !Enum.IsDefined(j)))
        {
            throw new ArgumentOutOfRangeException(nameof(ukObservation), "The country setting observation is undefined.");
        }

        var key = new Key(usActive, usObservation, jpActive, jpObservation, ukObservation);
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

    // Exactly what the shipped product serves when the UK is not activated: the Japan owner's pipeline (which is the U.S. owner's until Japan is activated), or the
    // shipped default.
    private DetectionPipeline WithoutUk()
    {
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

        detectors.AddRange(UkIntegrationCandidates.CreateDetectors());
        scopes.Add(UkPackScope.Create(key.UkObservation));

        if (key.UsActive)
        {
            // The U.S. pack is active too: the very composer the U.S. owner uses, with the Japan (if active) and UK detectors and scopes added to it.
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
