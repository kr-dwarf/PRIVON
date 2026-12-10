using Privon.Detection;
using Privon.Detection.Family;
using Privon.Detection.Scope;
using Privon.Storage;
using Privon.UsProductIntegration;

namespace Privon.JpProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: The shipped product's EXPLICIT OPT-IN gate for the JAPAN pack (0.4.1), independent of the United States pack: the layer above Japan's own ON/OFF
//       choice that says whether the user has ever explicitly turned Japan detection on, and the owner that serves a pipeline accordingly.
// TRUTH: Same shape as UsOptInGate / UsGatedOptInOwner, deliberately. Before a Japan activation exists the owner returns EXACTLY what the U.S. owner returns
//        (the shipped Korean + Global pipeline, or the U.S. opt-in pipeline if the user activated that), and no Japan detector is constructed. That is NOT an
//        "authenticated OFF": the Japan country setting is never consulted and never written. Only an INTACT, user-action activation record opens the gate;
//        from then on the same per-country choice contract the U.S. pack follows governs (only an intact authenticated Off stops the pack; Missing / Corrupt /
//        Unauthenticated / UnknownVersion keep it running -- FAIL_TOWARD_PROTECTION). An activation record that cannot be verified keeps Japan OFF and is
//        reported as "cannot be verified" -- never as ON.
//        Japan needs no authority data (no external snapshot), so there is no "Unavailable" gate: a Japan detector is Ready or does not exist.
// FROZEN: The two packs are independent. Japan ON/OFF never changes what the U.S. pack does, and the U.S. choice never changes what Japan does. The pipeline
//         for a combination is a pure function of (U.S. gate + observation, Japan observation) and is rebuilt only when that key changes.
// DO_NOT: Map "never selected" or "cannot be verified" to CountrySettingObservation.AuthenticatedOff, write a choice or an activation from here, activate on
//         a default, serve a Japan pipeline before an intact activation, or touch the Korean / Global detectors.
// NAVIGATE: UsGatedOptInOwner (the U.S. gate this composes on), PrivonLocalStore.LoadCountryActivation / SaveCountryActivation (country id "Japan"),
//           PrivonApp CountryChoiceService (the only writer, from a Settings user action).

/// <summary>Where the explicit Japan opt-in stands. <see cref="NotSelected"/> is the zero value: nothing runs until the user chose it.</summary>
public enum JpOptInGate
{
    /// <summary>No verified activation record was found for Japan (never activated, or the record is absent from a missing or replaced file; this is not proof of the user's earlier intent): no Japan detector exists in the pipeline.</summary>
    NotSelected = 0,

    /// <summary>An activation record exists but cannot be verified (corrupt, unauthenticated, newer format, no usable key): Japan detection stays off.</summary>
    Unverifiable,

    /// <summary>An intact activation by the user: the Japan detectors run, following the per-country choice contract.</summary>
    OptedIn,
}

public static class JpOptInGateRules
{
    /// <summary>The gate for an activation record's state. An intact On is the only way to <see cref="JpOptInGate.OptedIn"/>.</summary>
    public static JpOptInGate Resolve(CountryChoiceState activation) => activation switch
    {
        CountryChoiceState.On => JpOptInGate.OptedIn,
        CountryChoiceState.Missing => JpOptInGate.NotSelected,
        _ => JpOptInGate.Unverifiable,   // Corrupt / Unauthenticated / UnknownVersion -- and an Off, which an activation record never holds
    };
}

/// <summary>What the store can say about the user's explicit activation of the Japan pack right now.</summary>
public interface IJpActivationSource
{
    /// <summary><see cref="CountryChoiceState.On"/> only for an intact user-action record; Missing when no verified activation record is found for Japan (not proof that it was never activated); any other state when it cannot be verified. Throwing is read as "cannot be verified".</summary>
    CountryChoiceState Read();
}

public sealed class StoreBackedJpActivationSource : IJpActivationSource
{
    public const string CountryId = "Japan";

    private readonly PrivonLocalStore _store;

    public StoreBackedJpActivationSource(PrivonLocalStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

    public CountryChoiceState Read() => _store.LoadCountryActivation(CountryId).State;
}

public static class JpPackScope
{
    /// <summary>The Japan pack scope: all eight identities are what an active pack promises to run. Only an authenticated Off stops it.</summary>
    public static CountryPackScope Create(CountrySettingObservation setting) =>
        new(CountryPack.Japan, setting, JpIntegrationCandidates.DetectorIds, []);
}

/// <summary>
/// Serves the shipped product's detection with the Japan opt-in: whatever the U.S. owner serves until the user has explicitly activated Japan detection,
/// then a pipeline that also runs the Japan detectors (and the U.S. ones, when the user activated those too).
/// </summary>
public sealed class JpGatedOptInOwner : IDisposable
{
    private readonly record struct Key(bool UsActive, CountrySettingObservation? UsObservation, CountrySettingObservation JpObservation);

    private readonly UsGatedOptInOwner? _us;
    private readonly ICountrySettingSource _usChoice;
    private readonly ICountrySettingSource _jpChoice;
    private readonly IJpActivationSource _activation;
    private readonly PrivonLocalStore? _store;
    private readonly object _gate = new();
    private (Key Key, DetectionPipeline Pipeline)? _cached;
    private DetectionPipeline? _shipped;
    private int _disposed;

    private JpGatedOptInOwner(
        UsGatedOptInOwner? us, ICountrySettingSource usChoice, ICountrySettingSource jpChoice, IJpActivationSource activation, PrivonLocalStore? store)
    {
        _us = us;
        _usChoice = usChoice;
        _jpChoice = jpChoice;
        _activation = activation;
        _store = store;
    }

    /// <summary>The shipped configuration: the real store's Japan choice and activation, layered over the U.S. owner built over the same store.</summary>
    public static JpGatedOptInOwner CreateProduction(PrivonLocalStore store, UsGatedOptInOwner? us)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new JpGatedOptInOwner(
            us,
            new StoreBackedCountrySettingSource(store),
            new StoreBackedCountrySettingSource(store, CountryPack.Japan),
            new StoreBackedJpActivationSource(store),
            store);
    }

    /// <summary>Any sources (tests, fixtures). <paramref name="us"/> may be null: then the base pipeline is the shipped default.</summary>
    public static JpGatedOptInOwner Create(
        UsGatedOptInOwner? us, ICountrySettingSource usChoice, ICountrySettingSource jpChoice, IJpActivationSource activation)
    {
        ArgumentNullException.ThrowIfNull(usChoice);
        ArgumentNullException.ThrowIfNull(jpChoice);
        ArgumentNullException.ThrowIfNull(activation);
        return new JpGatedOptInOwner(us, usChoice, jpChoice, activation, store: null);
    }

    /// <summary>The store this owner reads from (null for an owner built from bare sources).</summary>
    public PrivonLocalStore? Store => _store;

    /// <summary>How many Japan pipelines were built (a rebuild happens only when the key changed). Diagnostic.</summary>
    public int BuildCount => Volatile.Read(ref _buildCount);

    private int _buildCount;

    /// <summary>The gate right now, read from the activation record at this moment (never cached).</summary>
    public JpOptInGate CurrentGate()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        CountryChoiceState state;
        try { state = _activation.Read(); }
        catch (Exception) { state = CountryChoiceState.Unauthenticated; }   // cannot tell: Japan stays off, everything else keeps running
        return JpOptInGateRules.Resolve(state);
    }

    /// <summary>The pipeline for THIS scan.</summary>
    public DetectionPipeline CurrentPipeline()
    {
        if (CurrentGate() != JpOptInGate.OptedIn) return WithoutJapan();

        bool usActive = _us is not null && _us.CurrentGate() == UsOptInGate.OptedIn;
        CountrySettingObservation? usObservation = usActive ? _usChoice.Read() : null;     // a throw is "cannot tell": the scan fails, as in the U.S. host
        var jpObservation = _jpChoice.Read();
        if (!Enum.IsDefined(jpObservation) || (usObservation is { } u && !Enum.IsDefined(u)))
        {
            throw new ArgumentOutOfRangeException(nameof(jpObservation), "The country setting observation is undefined.");
        }

        var key = new Key(usActive, usObservation, jpObservation);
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

    // Exactly what the shipped product serves when Japan is not activated: the U.S. owner's pipeline, or the shipped default.
    private DetectionPipeline WithoutJapan()
    {
        if (_us is not null) return _us.CurrentPipeline();
        lock (_gate) return _shipped ??= DetectionPipeline.CreateDefault();
    }

    private static DetectionPipeline Build(Key key)
    {
        var japan = JpPackScope.Create(key.JpObservation);
        var detectors = new List<IDetector>(UsOptInOwner.ShippedDetectors());
        detectors.AddRange(JpIntegrationCandidates.CreateDetectors());

        if (key.UsActive)
        {
            // The U.S. pack is active too: the very composer the U.S. owner uses, with the Japan detectors and scope added to it.
            return UsOptInPipeline.CreateWithRegistry(
                additionalDetectors: detectors,
                unitedStatesSetting: key.UsObservation,
                authority: UsAuthoritySet.Production,
                additionalScopes: [japan]).Pipeline;
        }

        var registry = DetectorRegistry.Create(detectors);
        return new DetectionPipeline(registry, new EmptyDetectorFamilyArbiterProvider(), [], [japan]);
    }

    public void Dispose() => Interlocked.Exchange(ref _disposed, 1);
}
