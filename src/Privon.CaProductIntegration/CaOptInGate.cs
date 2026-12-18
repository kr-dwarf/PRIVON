using Privon.BrProductIntegration;
using Privon.Detection;
using Privon.Detection.Family;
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
    private readonly record struct Key(
        bool UsActive, CountrySettingObservation? UsObservation, bool JpActive, CountrySettingObservation? JpObservation,
        bool UkActive, CountrySettingObservation? UkObservation, bool BrActive, CountrySettingObservation? BrObservation,
        bool InActive, CountrySettingObservation? InObservation, CountrySettingObservation CaObservation);

    private readonly UsGatedOptInOwner? _us;
    private readonly JpGatedOptInOwner? _jp;
    private readonly UkGatedOptInOwner? _uk;
    private readonly BrGatedOptInOwner? _br;
    private readonly InGatedOptInOwner? _in;
    private readonly ICountrySettingSource _usChoice;
    private readonly ICountrySettingSource _jpChoice;
    private readonly ICountrySettingSource _ukChoice;
    private readonly ICountrySettingSource _brChoice;
    private readonly ICountrySettingSource _inChoice;
    private readonly ICountrySettingSource _caChoice;
    private readonly ICaActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private readonly object _gate = new();
    private (Key Key, DetectionPipeline Pipeline)? _cached;
    private DetectionPipeline? _shipped;
    private int _disposed;
    private int _buildCount;

    private CaGatedOptInOwner(
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in, ICountrySettingSource usChoice,
        ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, ICountrySettingSource caChoice,
        ICaActivationSource activation, PrivonLocalStore? store)
    {
        _us = us;
        _jp = jp;
        _uk = uk;
        _br = br;
        _in = @in;
        _usChoice = usChoice;
        _jpChoice = jpChoice;
        _ukChoice = ukChoice;
        _brChoice = brChoice;
        _inChoice = inChoice;
        _caChoice = caChoice;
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
        UsGatedOptInOwner? us, JpGatedOptInOwner? jp, UkGatedOptInOwner? uk, BrGatedOptInOwner? br, InGatedOptInOwner? @in, ICountrySettingSource usChoice,
        ICountrySettingSource jpChoice, ICountrySettingSource ukChoice, ICountrySettingSource brChoice, ICountrySettingSource inChoice, ICountrySettingSource caChoice,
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

    public int BuildCount => Volatile.Read(ref _buildCount);

    public CaOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: Canada stays off, everything else keeps running
        return CaOptInGateRules.Resolve(state);
    }

    public DetectionPipeline CurrentPipeline()
    {
        if (CurrentGate() != CaOptInGate.OptedIn) return WithoutCanada();

        bool usActive = _us is not null && _us.CurrentGate() == UsOptInGate.OptedIn;
        bool jpActive = _jp is not null && _jp.CurrentGate() == JpOptInGate.OptedIn;
        bool ukActive = _uk is not null && _uk.CurrentGate() == UkOptInGate.OptedIn;
        bool brActive = _br is not null && _br.CurrentGate() == BrOptInGate.OptedIn;
        bool inActive = _in is not null && _in.CurrentGate() == InOptInGate.OptedIn;
        CountrySettingObservation? usObservation = usActive ? _usChoice.Read() : null;     // a throw is "cannot tell": the scan fails, as in the other hosts
        CountrySettingObservation? jpObservation = jpActive ? _jpChoice.Read() : null;
        CountrySettingObservation? ukObservation = ukActive ? _ukChoice.Read() : null;
        CountrySettingObservation? brObservation = brActive ? _brChoice.Read() : null;
        CountrySettingObservation? inObservation = inActive ? _inChoice.Read() : null;
        var caObservation = _caChoice.Read();
        if (!Enum.IsDefined(caObservation) || !Defined(usObservation) || !Defined(jpObservation) || !Defined(ukObservation) || !Defined(brObservation) || !Defined(inObservation))
        {
            throw new ArgumentOutOfRangeException(nameof(caObservation), "The country setting observation is undefined.");
        }

        var key = new Key(usActive, usObservation, jpActive, jpObservation, ukActive, ukObservation, brActive, brObservation, inActive, inObservation, caObservation);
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

    // Exactly what the shipped product serves when Canada is not activated: the pipeline of the layer below, or the shipped default.
    private DetectionPipeline WithoutCanada()
    {
        if (_in is not null) return _in.CurrentPipeline();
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

        if (key.InActive)
        {
            detectors.AddRange(InIntegrationCandidates.CreateDetectors());
            scopes.Add(InPackScope.Create(key.InObservation!.Value));
        }

        detectors.AddRange(CaIntegrationCandidates.CreateDetectors());
        scopes.Add(CaPackScope.Create(key.CaObservation));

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
