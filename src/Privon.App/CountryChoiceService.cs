using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.AuProductIntegration;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.App;

// [PRIVON-AI-HANDOFF]
// ROLE: The Settings-side owner of the United States ON/OFF choice: stores a user's choice and reads back what the store can verify.
// TRUTH: SetUnitedStates records the choice with the SettingsUserAction origin and then RE-READS it; it returns only when the store reads back exactly
//        the requested choice. That the call came from a user input is the Settings surface's property; this service cannot see a person, and the origin
//        it writes is a claim by the caller (SettingsCoordinator, on a surface event), not a proof of intent.
// FROZEN: A request is applied only if it came through the one coordinator handler that exists only when this service was supplied (the explicit internal
//         opt-in). A repeated request for the state already stored writes nothing. A record of a newer format version is never overwritten.
//         SHIPPED OPT-IN (P1): when built with an activation store (ForShippedOptIn), turning United States detection ON records TWO things, in this order --
//         the country choice On, then the activation ("the user explicitly turned it on") -- each read back; turning it OFF records only the choice Off.
//         The control shows the EFFECTIVE state: unchecked until an intact activation exists, whatever the country record says. A request that fails
//         part-way can leave the country choice changed while the activation is absent, so detection stays off and the screen (re-read from the store) says
//         so; no atomicity across the two records is claimed. The two packs share the same two store files (one per record kind) with a separate entry per country;
//         a save over a missing, damaged or stale file replaces that file as a whole.
// DO_NOT: Call this from anywhere but SettingsCoordinator's United States handler, show a choice as stored before it reads back, or use this to enable
//         the United States detectors (the opt-in pipeline owner decides that; this only records the user's choice and activation).
// NAVIGATE: SettingsCoordinator.HandleCountryToggle; PrivonLocalStore.SaveCountryChoice / LoadCountryChoice; the tools-side StoreBackedCountrySettingSource.

/// <summary>The two store operations this service needs, as a seam so that "the save reported success but the choice did not read back" can be exercised.</summary>
internal interface ICountryChoiceStore
{
    CountryChoiceRead Load(string country);

    void Save(string country, bool enabled, CountryChoiceOrigin origin);
}

internal sealed class PrivonLocalCountryChoiceStore(PrivonLocalStore store) : ICountryChoiceStore
{
    public CountryChoiceRead Load(string country) => store.LoadCountryChoice(country);

    public void Save(string country, bool enabled, CountryChoiceOrigin origin) => store.SaveCountryChoice(country, enabled, origin);
}

/// <summary>The two store operations the shipped opt-in needs for the ACTIVATION record (a seam, like <see cref="ICountryChoiceStore"/>).</summary>
internal interface ICountryActivationStore
{
    CountryChoiceRead Load(string country);

    void Save(string country, CountryChoiceOrigin origin);
}

internal sealed class PrivonLocalCountryActivationStore(PrivonLocalStore store) : ICountryActivationStore
{
    public CountryChoiceRead Load(string country) => store.LoadCountryActivation(country);

    public void Save(string country, CountryChoiceOrigin origin) => store.SaveCountryActivation(country, origin);
}

internal sealed class CountryChoiceService
{
    public const string UnitedStatesId = "UnitedStates";
    public const string JapanId = "Japan";
    public const string UnitedKingdomId = "UnitedKingdom";
    public const string BrazilId = "Brazil";
    public const string IndiaId = "India";
    public const string CanadaId = "Canada";
    public const string AustraliaId = "Australia";

    private readonly ICountryChoiceStore _store;
    private readonly ICountryActivationStore? _activation;
    private readonly Func<bool>? _authorityUsable;
    private readonly bool _offerJapan;
    private readonly bool _offerUk;
    private readonly bool _offerBr;
    private readonly bool _offerIn;
    private readonly bool _offerCa;
    private readonly bool _offerAu;

    public CountryChoiceService(PrivonLocalStore store)
        : this(new PrivonLocalCountryChoiceStore(store ?? throw new ArgumentNullException(nameof(store))))
    {
    }

    internal CountryChoiceService(ICountryChoiceStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    // The shipped opt-in (P1): the service also owns the activation record, and the control shows the effective state under the gate.
    internal CountryChoiceService(ICountryChoiceStore store, ICountryActivationStore activation, Func<bool> authorityUsable, bool offerJapan = false, bool offerUk = false, bool offerBr = false, bool offerIn = false, bool offerCa = false, bool offerAu = false)
        : this(store)
    {
        ArgumentNullException.ThrowIfNull(activation);
        ArgumentNullException.ThrowIfNull(authorityUsable);
        _activation = activation;
        _authorityUsable = authorityUsable;
        _offerJapan = offerJapan;
        _offerUk = offerUk;
        _offerBr = offerBr;
        _offerIn = offerIn;
        _offerCa = offerCa;
        _offerAu = offerAu;
    }

    /// <summary>The shipped configuration: the real store for both records, and the owner's statement of whether the production authority is usable.</summary>
    internal static CountryChoiceService ForShippedOptIn(PrivonLocalStore store, Func<bool> authorityUsable, bool offerJapan = false, bool offerUk = false, bool offerBr = false, bool offerIn = false, bool offerCa = false, bool offerAu = false)
    {
        ArgumentNullException.ThrowIfNull(store);
        return new CountryChoiceService(new PrivonLocalCountryChoiceStore(store), new PrivonLocalCountryActivationStore(store), authorityUsable, offerJapan, offerUk, offerBr, offerIn, offerCa, offerAu);
    }

    /// <summary>
    /// Stores the user's choice and returns the verified read-back. Throws when it cannot be stored or the read-back is not the requested choice
    /// (no usable key, a newer-format record, an IO failure, or a record that does not verify). A failure part-way can leave one of the two records (the
    /// choice, the activation) changed; nothing here promises that every failure leaves the previous bytes in place.
    /// </summary>
    public CountryChoiceRead SetUnitedStates(bool enabled)
    {
        if (_activation is null) return SetChoice(UnitedStatesId, enabled);

        if (!_authorityUsable!())
        {
            throw new InvalidOperationException("United States detection is not available: the production authority is not fully usable.");
        }

        var read = SetChoice(UnitedStatesId, enabled);
        if (enabled && _activation.Load(UnitedStatesId).State != CountryChoiceState.On)
        {
            _activation.Save(UnitedStatesId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(UnitedStatesId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    private CountryChoiceRead SetChoice(string country, bool enabled)
    {
        var wanted = enabled ? CountryChoiceState.On : CountryChoiceState.Off;

        var current = _store.Load(country);
        if (current.State == wanted) return current;                    // a repeated request: nothing to write

        _store.Save(country, enabled, CountryChoiceOrigin.SettingsUserAction);

        var after = _store.Load(country);
        if (after.State != wanted)
        {
            throw new InvalidOperationException("The country choice was not read back as the requested choice.");
        }

        return after;
    }

    /// <summary>
    /// What the Settings control shows: the EFFECTIVE state (only a verified Off is unchecked), why it is that, and whether a change could be stored.
    /// </summary>
    public UnitedStatesChoiceView ViewUnitedStates(bool masterKeyUnavailable)
    {
        var read = _store.Load(UnitedStatesId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        if (_activation is null)
        {
            return new UnitedStatesChoiceView(Enabled: read.State != CountryChoiceState.Off, Basis: read.State, Editable: choiceEditable);
        }

        // The shipped opt-in: nothing is ON before an intact activation, however the country record reads.
        var activation = _activation.Load(UnitedStatesId);
        var gate = UsOptInGateRules.Resolve(activation.State, _authorityUsable!());
        return gate switch
        {
            UsOptInGate.OptedIn => new UnitedStatesChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            UsOptInGate.Unavailable => new UnitedStatesChoiceView(false, read.State, false, gate),
            UsOptInGate.Unverifiable => new UnitedStatesChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new UnitedStatesChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    // ------------------------------------------------------------------------------------------------------------------ Japan (0.4.1)
    // The Japan control follows EXACTLY the shipped U.S. opt-in rules, with its own country id: turning it ON records the country choice On and then the
    // activation (each read back); turning it OFF records only the choice Off. The two packs keep a separate entry per country inside the same two store
    // files. A Japan request does not write the United States entry, but a save over a missing, damaged or stale file replaces that file as a whole, which
    // discards any other country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    /// <summary>True when the composition serves a Japan pack, so the Settings control is offered.</summary>
    public bool JapanOffered => _offerJapan && _activation is not null;

    /// <summary>Stores the user's Japan choice and activation and returns the verified read-back. Throws when it cannot; a failure after the choice was saved can leave the choice changed with no activation recorded.</summary>
    public CountryChoiceRead SetJapan(bool enabled)
    {
        if (!JapanOffered)
        {
            throw new InvalidOperationException("Japan detection is not offered by this composition.");
        }

        var read = SetChoice(JapanId, enabled);
        if (enabled && _activation!.Load(JapanId).State != CountryChoiceState.On)
        {
            _activation.Save(JapanId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(JapanId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The Japan activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    /// <summary>What the Japan control shows: the EFFECTIVE state under the gate (nothing is ON before an intact activation), why, and whether it can be changed. Null when not offered.</summary>
    public JapanChoiceView? ViewJapan(bool masterKeyUnavailable)
    {
        if (!JapanOffered) return null;

        var read = _store.Load(JapanId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(JapanId);
        var gate = JpOptInGateRules.Resolve(activation.State);
        return gate switch
        {
            JpOptInGate.OptedIn => new JapanChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            JpOptInGate.Unverifiable => new JapanChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new JapanChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    /// <summary>
    /// The raw facts the tray's Japan line is drawn from, read fresh at this moment: one activation read (classified by the canonical <see cref="JpOptInGateRules"/>) and,
    /// ONLY when that gate is open, one choice read -- one or two <c>Load</c> calls, never a save. Null when this composition does not offer Japan (then no line is
    /// shown). It stores nothing, resolves no key (the caller passes the store's own existing key flag), re-authenticates nothing and builds no pipeline; like every read
    /// of the store, a read may advance the process's in-memory highest-seen revision. It cannot show that the two records belong together: they are separate files.
    /// A load that throws propagates; the caller shows that as Unknown, never as an earlier state.
    /// </summary>
    public JapanReadinessSnapshot? ReadJapanReadiness(bool masterKeyUnavailable)
    {
        if (!JapanOffered) return null;

        var activation = _activation!.Load(JapanId).State;
        var gate = JpOptInGateRules.Resolve(activation);
        CountryChoiceState? choice = gate == JpOptInGate.OptedIn ? _store.Load(JapanId).State : null;
        return new JapanReadinessSnapshot(gate, activation, choice, masterKeyUnavailable);
    }

    // ------------------------------------------------------------------------------------------------------------------ United Kingdom, Brazil, India, Canada, Australia
    // These five controls (0.4.2 - 0.4.6) follow EXACTLY the Japan / shipped U.S. opt-in rules, each with its own country id: turning one ON records the country
    // choice On and then the activation (each read back); turning it OFF records only the choice Off. The packs keep a separate entry per country inside the same
    // two store files. A request for one does not write another country's entry, but a save over a missing, damaged or stale file replaces that file as a whole,
    // which discards any other country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    public bool UkOffered => _offerUk && _activation is not null;

    public CountryChoiceRead SetUk(bool enabled) => SetPack(UkOffered, UnitedKingdomId, "United Kingdom", enabled);

    public UkChoiceView? ViewUk(bool masterKeyUnavailable) => ViewPack(
        UkOffered, UnitedKingdomId, masterKeyUnavailable, UkOptInGateRules.Resolve, UkOptInGate.OptedIn, UkOptInGate.Unverifiable,
        static (enabled, basis, editable, gate) => new UkChoiceView(enabled, basis, editable, gate));

    public UkReadinessSnapshot? ReadUkReadiness(bool masterKeyUnavailable) =>
        ReadPack(UkOffered, UnitedKingdomId, UkOptInGateRules.Resolve, UkOptInGate.OptedIn) is { } read
            ? new UkReadinessSnapshot(read.Gate, read.Activation, read.Choice, masterKeyUnavailable)
            : null;

    public bool BrOffered => _offerBr && _activation is not null;

    public CountryChoiceRead SetBr(bool enabled) => SetPack(BrOffered, BrazilId, "Brazil", enabled);

    public BrChoiceView? ViewBr(bool masterKeyUnavailable) => ViewPack(
        BrOffered, BrazilId, masterKeyUnavailable, BrOptInGateRules.Resolve, BrOptInGate.OptedIn, BrOptInGate.Unverifiable,
        static (enabled, basis, editable, gate) => new BrChoiceView(enabled, basis, editable, gate));

    public BrReadinessSnapshot? ReadBrReadiness(bool masterKeyUnavailable) =>
        ReadPack(BrOffered, BrazilId, BrOptInGateRules.Resolve, BrOptInGate.OptedIn) is { } read
            ? new BrReadinessSnapshot(read.Gate, read.Activation, read.Choice, masterKeyUnavailable)
            : null;

    public bool InOffered => _offerIn && _activation is not null;

    public CountryChoiceRead SetIn(bool enabled) => SetPack(InOffered, IndiaId, "India", enabled);

    public InChoiceView? ViewIn(bool masterKeyUnavailable) => ViewPack(
        InOffered, IndiaId, masterKeyUnavailable, InOptInGateRules.Resolve, InOptInGate.OptedIn, InOptInGate.Unverifiable,
        static (enabled, basis, editable, gate) => new InChoiceView(enabled, basis, editable, gate));

    public InReadinessSnapshot? ReadInReadiness(bool masterKeyUnavailable) =>
        ReadPack(InOffered, IndiaId, InOptInGateRules.Resolve, InOptInGate.OptedIn) is { } read
            ? new InReadinessSnapshot(read.Gate, read.Activation, read.Choice, masterKeyUnavailable)
            : null;

    public bool CaOffered => _offerCa && _activation is not null;

    public CountryChoiceRead SetCa(bool enabled) => SetPack(CaOffered, CanadaId, "Canada", enabled);

    public CaChoiceView? ViewCa(bool masterKeyUnavailable) => ViewPack(
        CaOffered, CanadaId, masterKeyUnavailable, CaOptInGateRules.Resolve, CaOptInGate.OptedIn, CaOptInGate.Unverifiable,
        static (enabled, basis, editable, gate) => new CaChoiceView(enabled, basis, editable, gate));

    public CaReadinessSnapshot? ReadCaReadiness(bool masterKeyUnavailable) =>
        ReadPack(CaOffered, CanadaId, CaOptInGateRules.Resolve, CaOptInGate.OptedIn) is { } read
            ? new CaReadinessSnapshot(read.Gate, read.Activation, read.Choice, masterKeyUnavailable)
            : null;

    public bool AuOffered => _offerAu && _activation is not null;

    public CountryChoiceRead SetAu(bool enabled) => SetPack(AuOffered, AustraliaId, "Australia", enabled);

    public AuChoiceView? ViewAu(bool masterKeyUnavailable) => ViewPack(
        AuOffered, AustraliaId, masterKeyUnavailable, AuOptInGateRules.Resolve, AuOptInGate.OptedIn, AuOptInGate.Unverifiable,
        static (enabled, basis, editable, gate) => new AuChoiceView(enabled, basis, editable, gate));

    public AuReadinessSnapshot? ReadAuReadiness(bool masterKeyUnavailable) =>
        ReadPack(AuOffered, AustraliaId, AuOptInGateRules.Resolve, AuOptInGate.OptedIn) is { } read
            ? new AuReadinessSnapshot(read.Gate, read.Activation, read.Choice, masterKeyUnavailable)
            : null;

    private CountryChoiceRead SetPack(bool offered, string country, string name, bool enabled)
    {
        if (!offered)
        {
            throw new InvalidOperationException($"{name} detection is not offered by this composition.");
        }

        var read = SetChoice(country, enabled);
        if (enabled && _activation!.Load(country).State != CountryChoiceState.On)
        {
            _activation.Save(country, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(country).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException($"The {name} activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    private TView? ViewPack<TGate, TView>(
        bool offered, string country, bool masterKeyUnavailable, Func<CountryChoiceState, TGate> resolve, TGate optedIn, TGate unverifiable,
        Func<bool, CountryChoiceState, bool, TGate, TView> view)
        where TGate : struct, Enum
        where TView : class
    {
        if (!offered) return null;

        var read = _store.Load(country);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(country);
        var gate = resolve(activation.State);
        var comparer = EqualityComparer<TGate>.Default;
        if (comparer.Equals(gate, optedIn)) return view(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate);
        if (comparer.Equals(gate, unverifiable)) return view(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate);
        return view(false, read.State, choiceEditable, gate);
    }

    // The two records the tray line of one of these packs is drawn from: the activation and, only when it opens the gate, the choice.
    private (TGate Gate, CountryChoiceState Activation, CountryChoiceState? Choice)? ReadPack<TGate>(
        bool offered, string country, Func<CountryChoiceState, TGate> resolve, TGate optedIn)
        where TGate : struct, Enum
    {
        if (!offered) return null;

        var activation = _activation!.Load(country).State;
        var gate = resolve(activation);
        CountryChoiceState? choice = EqualityComparer<TGate>.Default.Equals(gate, optedIn) ? _store.Load(country).State : null;
        return (gate, activation, choice);
    }
}
