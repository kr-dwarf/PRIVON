using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.Detection.Family;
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
    private readonly record struct Key(
        bool UsActive, CountrySettingObservation? UsObservation, bool JpActive, CountrySettingObservation? JpObservation,
        bool UkActive, CountrySettingObservation? UkObservation, bool BrActive, CountrySettingObservation? BrObservation, CountrySettingObservation InObservation);

    private readonly UsGatedOptInOwner? _us;
    private readonly JpGatedOptInOwner? _jp;
    private readonly UkGatedOptInOwner? _uk;
    private readonly BrGatedOptInOwner? _br;
    private readonly ICountrySettingSource _usChoice;
    private readonly ICountrySettingSource _jpChoice;
    private readonly ICountrySettingSource _ukChoice;
    private readonly ICountrySettingSource _brChoice;
    private readonly ICountrySettingSource _inChoice;
    private readonly IInActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private readonly object _gate = new();
    private (Key Key, DetectionPipeline Pipeline)? _cached;
    private DetectionPipeline? _shipped;
    private int _disposed;
    private int _buildCount;

    private InGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, ICountrySettingSource usChoice, ICountrySettingSource jpChoice,
        ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, IInActivationSource activation, PrivonLocalStore? store)
    {
        _us = us;
        _jp = jp;
        _uk = uk;
        _br = br;
        _usChoice = usChoice;
        _jpChoice = jpChoice;
        _ukChoice = ukChoice;
        _brChoice = brChoice;
        _inChoice = inChoice;
        _activation = activation;
        _store = store;
    }

    public static InGatedOptInOwner CreateProduction(PrivonLocalStore store, UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br)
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
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, ICountrySettingSource usChoice, ICountrySettingSource jpChoice,
        ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, IInActivationSource activation)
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

    public int BuildCount => Volatile.Read(ref _buildCount);

    public InOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: India stays off, everything else keeps running
        return InOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline()
    {
        if (CurrentGate() != InOptInGate.OptedIn) return WithoutIndia();

        bool usActive = _us is not null && _us.CurrentGate() == UsOptInGate.OptedIn;
        bool jpActive = _jp is not null && _jp.CurrentGate() == JpOptInGate.OptedIn;
        bool ukActive = _uk is not null && _uk.CurrentGate() == UkOptInGate.OptedIn;
        bool brActive = _br is not null && _br.CurrentGate() == BrOptInGate.OptedIn;
        CountrySettingObservation? usObservation = usActive ? _usChoice.Read() : null;     // a throw is "cannot tell": the scan fails, as in the other hosts
        CountrySettingObservation? jpObservation = jpActive ? _jpChoice.Read() : null;
        CountrySettingObservation? ukObservation = ukActive ? _ukChoice.Read() : null;
        CountrySettingObservation? brObservation = brActive ? _brChoice.Read() : null;
        var inObservation = _inChoice.Read();
        if (!Enum.IsDefined(inObservation) || !Defined(usObservation) || !Defined(jpObservation) || !Defined(ukObservation) || !Defined(brObservation))
        {
            throw new ArgumentOutOfRangeException(nameof(inObservation), "The country setting observation is undefined.");
        }

        var key = new Key(usActive, usObservation, jpActive, jpObservation, ukActive, ukObservation, brActive, brObservation, inObservation);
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

    // Exactly what the shipped product serves when India is not activated: the pipeline of the layer below, or the shipped default.
    private DetectionPipeline WithoutIndia()
    {
        if (_br is not null) return _br.CurrentPipeline();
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

        if (key.BrActive)
        {
            detectors.AddRange(BrIntegrationCandidates.CreateDetectors());
            scopes.Add(BrPackScope.Create(key.BrObservation!.Value));
        }

        detectors.AddRange(InIntegrationCandidates.CreateDetectors());
        scopes.Add(InPackScope.Create(key.InObservation));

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
