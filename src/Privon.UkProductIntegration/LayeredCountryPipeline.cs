using Privon.Detection;
using Privon.Detection.Family;
using Privon.Detection.Scope;
using Privon.JpProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.UkProductIntegration;

// [PRIVON-AI-HANDOFF]
// ROLE: What the opt-in owners of the United Kingdom, Brazil, India, Canada and Australia packs do the same way: read the gates and the choices of the packs below,
//       compose one pipeline from every activated pack, and keep it until one of those answers changes. It serves the pack that owns it only while that owner's own
//       gate is open; otherwise it hands out what the layer below serves.
// TRUTH: The reading order is part of the behaviour: every lower gate first (United States, then lowest pack up), then the choices of the open ones in the same order,
//        then the owning pack's choice. A choice source that throws fails the scan; an undefined observation throws. A pipeline is a pure function of those
//        observations; the earlier one is dropped before another is built and is never served as a fallback.
// FROZEN: An inactive pack contributes no detector and no scope, and its choice is not read.
// DO_NOT: Move a pack's own gate, activation record or detector list here, or make the Japan or United States owners depend on this.
// NAVIGATE: UkGatedOptInOwner and the Brazil, India, Canada and Australia owners (the only users).

/// <summary>A pack below the one being served, as that one composes it. <see cref="Pipeline"/> is null when the composition has no owner for the pack.</summary>
public sealed record LowerCountryPack(
    Func<bool> IsActive,
    ICountrySettingSource Choice,
    Func<IReadOnlyList<IDetector>> CreateDetectors,
    Func<CountrySettingObservation, CountryPackScope> CreateScope,
    Func<DetectionPipeline>? Pipeline)
{
    /// <summary>The Japan pack, which keeps its own owner: how the packs above it compose it.</summary>
    public static LowerCountryPack Japan(JpGatedOptInOwner? owner, ICountrySettingSource choice) => new(
        () => owner is not null && owner.CurrentGate() == JpOptInGate.OptedIn,
        choice,
        JpIntegrationCandidates.CreateDetectors,
        JpPackScope.Create,
        owner is null ? null : owner.CurrentPipeline);
}

/// <summary>The composition and cache of one opt-in pack over the United States owner and the packs below it.</summary>
public sealed class LayeredCountryPipeline
{
    private readonly UsGatedOptInOwner? _unitedStates;
    private readonly ICountrySettingSource _unitedStatesChoice;
    private readonly LowerCountryPack[] _lower;   // lowest first
    private readonly ICountrySettingSource _choice;
    private readonly Func<IReadOnlyList<IDetector>> _createDetectors;
    private readonly Func<CountrySettingObservation, CountryPackScope> _createScope;
    private readonly string _observationName;
    private readonly object _gate = new();

    // Key: the observation of the United States, of each lower pack in order, and of the owning pack; null stands for a pack that is not active.
    private (CountrySettingObservation?[] Key, DetectionPipeline Pipeline)? _cached;
    private DetectionPipeline? _shipped;
    private int _buildCount;

    /// <param name="observationName">The parameter name an undefined observation is reported with.</param>
    public LayeredCountryPipeline(
        UsGatedOptInOwner? unitedStates,
        ICountrySettingSource unitedStatesChoice,
        IReadOnlyList<LowerCountryPack> lower,
        ICountrySettingSource choice,
        Func<IReadOnlyList<IDetector>> createDetectors,
        Func<CountrySettingObservation, CountryPackScope> createScope,
        string observationName)
    {
        _unitedStates = unitedStates;
        _unitedStatesChoice = unitedStatesChoice;
        _lower = [.. lower];
        _choice = choice;
        _createDetectors = createDetectors;
        _createScope = createScope;
        _observationName = observationName;
    }

    public int BuildCount => Volatile.Read(ref _buildCount);

    /// <summary>The pipeline with the owning pack in it. The owner calls this only while its own gate is open.</summary>
    public DetectionPipeline Current()
    {
        var observed = new CountrySettingObservation?[_lower.Length + 2];
        bool unitedStatesActive = _unitedStates is not null && _unitedStates.CurrentGate() == UsOptInGate.OptedIn;
        var active = new bool[_lower.Length];
        for (int i = 0; i < _lower.Length; i++) active[i] = _lower[i].IsActive();

        observed[0] = unitedStatesActive ? _unitedStatesChoice.Read() : null;     // a throw is "cannot tell": the scan fails, as in the other hosts
        for (int i = 0; i < _lower.Length; i++) observed[i + 1] = active[i] ? _lower[i].Choice.Read() : null;
        observed[^1] = _choice.Read();

        foreach (var observation in observed)
        {
            if (observation is { } value && !Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(_observationName, "The country setting observation is undefined.");
            }
        }

        lock (_gate)
        {
            if (_cached is { } cached && cached.Key.AsSpan().SequenceEqual(observed)) return cached.Pipeline;

            _cached = null;   // the pipeline for any other combination is never served again
            var pipeline = Build(observed);
            _cached = (observed, pipeline);
            Interlocked.Increment(ref _buildCount);
            return pipeline;
        }
    }

    /// <summary>Exactly what the shipped product serves when the owning pack is not activated: the highest lower owner's pipeline, or the shipped default.</summary>
    public DetectionPipeline Below()
    {
        for (int i = _lower.Length - 1; i >= 0; i--)
        {
            if (_lower[i].Pipeline is { } pipeline) return pipeline();
        }

        if (_unitedStates is not null) return _unitedStates.CurrentPipeline();
        lock (_gate) return _shipped ??= DetectionPipeline.CreateDefault();
    }

    private DetectionPipeline Build(CountrySettingObservation?[] observed)
    {
        var scopes = new List<CountryPackScope>();
        var detectors = new List<IDetector>(UsOptInOwner.ShippedDetectors());
        for (int i = 0; i < _lower.Length; i++)
        {
            if (observed[i + 1] is not { } setting) continue;
            detectors.AddRange(_lower[i].CreateDetectors());
            scopes.Add(_lower[i].CreateScope(setting));
        }

        detectors.AddRange(_createDetectors());
        scopes.Add(_createScope(observed[^1]!.Value));

        if (observed[0] is not null)
        {
            // The U.S. pack is active too: the very composer the U.S. owner uses, with the other active packs' detectors and scopes added to it.
            return UsOptInPipeline.CreateWithRegistry(
                additionalDetectors: detectors,
                unitedStatesSetting: observed[0],
                authority: UsAuthoritySet.Production,
                additionalScopes: scopes).Pipeline;
        }

        var registry = DetectorRegistry.Create(detectors);
        return new DetectionPipeline(registry, new EmptyDetectorFamilyArbiterProvider(), [], scopes);
    }
}
