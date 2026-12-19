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

    /// <summary>The stored United States choice as the store can verify it right now.</summary>
    public CountryChoiceRead LoadUnitedStates() => _store.Load(UnitedStatesId);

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

    // ------------------------------------------------------------------------------------------------------------------ United Kingdom (0.4.2)
    // The UK control follows EXACTLY the Japan / shipped U.S. opt-in rules, with its own country id ("UnitedKingdom"): turning it ON records the country choice On and
    // then the activation (each read back); turning it OFF records only the choice Off. The packs keep a separate entry per country inside the same two store files.
    // A UK request does not write another country's entry, but a save over a missing, damaged or stale file replaces that file as a whole, which discards any other
    // country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    public bool UkOffered => _offerUk && _activation is not null;

    public CountryChoiceRead SetUk(bool enabled)
    {
        if (!UkOffered)
        {
            throw new InvalidOperationException("United Kingdom detection is not offered by this composition.");
        }

        var read = SetChoice(UnitedKingdomId, enabled);
        if (enabled && _activation!.Load(UnitedKingdomId).State != CountryChoiceState.On)
        {
            _activation.Save(UnitedKingdomId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(UnitedKingdomId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The United Kingdom activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    public UkChoiceView? ViewUk(bool masterKeyUnavailable)
    {
        if (!UkOffered) return null;

        var read = _store.Load(UnitedKingdomId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(UnitedKingdomId);
        var gate = UkOptInGateRules.Resolve(activation.State);
        return gate switch
        {
            UkOptInGate.OptedIn => new UkChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            UkOptInGate.Unverifiable => new UkChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new UkChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    public UkReadinessSnapshot? ReadUkReadiness(bool masterKeyUnavailable)
    {
        if (!UkOffered) return null;

        var activation = _activation!.Load(UnitedKingdomId).State;
        var gate = UkOptInGateRules.Resolve(activation);
        CountryChoiceState? choice = gate == UkOptInGate.OptedIn ? _store.Load(UnitedKingdomId).State : null;
        return new UkReadinessSnapshot(gate, activation, choice, masterKeyUnavailable);
    }

    // ------------------------------------------------------------------------------------------------------------------ Brazil (0.4.3)
    // The Brazil control follows EXACTLY the Japan / shipped U.S. opt-in rules, with its own country id ("Brazil"): turning it ON records the country choice On and
    // then the activation (each read back); turning it OFF records only the choice Off. The packs keep a separate entry per country inside the same two store files.
    // A Brazil request does not write another country's entry, but a save over a missing, damaged or stale file replaces that file as a whole, which discards any other
    // country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    public bool BrOffered => _offerBr && _activation is not null;

    public CountryChoiceRead SetBr(bool enabled)
    {
        if (!BrOffered)
        {
            throw new InvalidOperationException("Brazil detection is not offered by this composition.");
        }

        var read = SetChoice(BrazilId, enabled);
        if (enabled && _activation!.Load(BrazilId).State != CountryChoiceState.On)
        {
            _activation.Save(BrazilId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(BrazilId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The Brazil activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    public BrChoiceView? ViewBr(bool masterKeyUnavailable)
    {
        if (!BrOffered) return null;

        var read = _store.Load(BrazilId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(BrazilId);
        var gate = BrOptInGateRules.Resolve(activation.State);
        return gate switch
        {
            BrOptInGate.OptedIn => new BrChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            BrOptInGate.Unverifiable => new BrChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new BrChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    public BrReadinessSnapshot? ReadBrReadiness(bool masterKeyUnavailable)
    {
        if (!BrOffered) return null;

        var activation = _activation!.Load(BrazilId).State;
        var gate = BrOptInGateRules.Resolve(activation);
        CountryChoiceState? choice = gate == BrOptInGate.OptedIn ? _store.Load(BrazilId).State : null;
        return new BrReadinessSnapshot(gate, activation, choice, masterKeyUnavailable);
    }

    // ------------------------------------------------------------------------------------------------------------------ India (0.4.4)
    // The India control follows EXACTLY the Japan / shipped U.S. opt-in rules, with its own country id ("India"): turning it ON records the country choice On and
    // then the activation (each read back); turning it OFF records only the choice Off. The packs keep a separate entry per country inside the same two store files.
    // An India request does not write another country's entry, but a save over a missing, damaged or stale file replaces that file as a whole, which discards any other
    // country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    public bool InOffered => _offerIn && _activation is not null;

    public CountryChoiceRead SetIn(bool enabled)
    {
        if (!InOffered)
        {
            throw new InvalidOperationException("India detection is not offered by this composition.");
        }

        var read = SetChoice(IndiaId, enabled);
        if (enabled && _activation!.Load(IndiaId).State != CountryChoiceState.On)
        {
            _activation.Save(IndiaId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(IndiaId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The India activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    public InChoiceView? ViewIn(bool masterKeyUnavailable)
    {
        if (!InOffered) return null;

        var read = _store.Load(IndiaId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(IndiaId);
        var gate = InOptInGateRules.Resolve(activation.State);
        return gate switch
        {
            InOptInGate.OptedIn => new InChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            InOptInGate.Unverifiable => new InChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new InChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    public InReadinessSnapshot? ReadInReadiness(bool masterKeyUnavailable)
    {
        if (!InOffered) return null;

        var activation = _activation!.Load(IndiaId).State;
        var gate = InOptInGateRules.Resolve(activation);
        CountryChoiceState? choice = gate == InOptInGate.OptedIn ? _store.Load(IndiaId).State : null;
        return new InReadinessSnapshot(gate, activation, choice, masterKeyUnavailable);
    }

    // ------------------------------------------------------------------------------------------------------------------ Canada (0.4.5)
    // The Canada control follows EXACTLY the Japan / shipped U.S. opt-in rules, with its own country id ("Canada"): turning it ON records the country choice On and
    // then the activation (each read back); turning it OFF records only the choice Off. The packs keep a separate entry per country inside the same two store files.
    // A Canada request does not write another country's entry, but a save over a missing, damaged or stale file replaces that file as a whole, which discards any other
    // country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    public bool CaOffered => _offerCa && _activation is not null;

    public CountryChoiceRead SetCa(bool enabled)
    {
        if (!CaOffered)
        {
            throw new InvalidOperationException("Canada detection is not offered by this composition.");
        }

        var read = SetChoice(CanadaId, enabled);
        if (enabled && _activation!.Load(CanadaId).State != CountryChoiceState.On)
        {
            _activation.Save(CanadaId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(CanadaId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The Canada activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    public CaChoiceView? ViewCa(bool masterKeyUnavailable)
    {
        if (!CaOffered) return null;

        var read = _store.Load(CanadaId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(CanadaId);
        var gate = CaOptInGateRules.Resolve(activation.State);
        return gate switch
        {
            CaOptInGate.OptedIn => new CaChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            CaOptInGate.Unverifiable => new CaChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new CaChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    public CaReadinessSnapshot? ReadCaReadiness(bool masterKeyUnavailable)
    {
        if (!CaOffered) return null;

        var activation = _activation!.Load(CanadaId).State;
        var gate = CaOptInGateRules.Resolve(activation);
        CountryChoiceState? choice = gate == CaOptInGate.OptedIn ? _store.Load(CanadaId).State : null;
        return new CaReadinessSnapshot(gate, activation, choice, masterKeyUnavailable);
    }

    // ------------------------------------------------------------------------------------------------------------------ Australia (0.4.6)
    // The Australia control follows EXACTLY the Japan / shipped U.S. opt-in rules, with its own country id ("Australia"): turning it ON records the country choice On and
    // then the activation (each read back); turning it OFF records only the choice Off. The packs keep a separate entry per country inside the same two store files.
    // An Australia request does not write another country's entry, but a save over a missing, damaged or stale file replaces that file as a whole, which discards any other
    // country's entry that was in it (the store keeps every other country's entry only while the existing file is intact).

    public bool AuOffered => _offerAu && _activation is not null;

    public CountryChoiceRead SetAu(bool enabled)
    {
        if (!AuOffered)
        {
            throw new InvalidOperationException("Australia detection is not offered by this composition.");
        }

        var read = SetChoice(AustraliaId, enabled);
        if (enabled && _activation!.Load(AustraliaId).State != CountryChoiceState.On)
        {
            _activation.Save(AustraliaId, CountryChoiceOrigin.SettingsUserAction);
            if (_activation.Load(AustraliaId).State != CountryChoiceState.On)
            {
                throw new InvalidOperationException("The Australia activation was not read back as the user's activation.");
            }
        }

        return read;
    }

    public AuChoiceView? ViewAu(bool masterKeyUnavailable)
    {
        if (!AuOffered) return null;

        var read = _store.Load(AustraliaId);
        bool choiceEditable = !masterKeyUnavailable && read.State != CountryChoiceState.UnknownVersion;
        var activation = _activation!.Load(AustraliaId);
        var gate = AuOptInGateRules.Resolve(activation.State);
        return gate switch
        {
            AuOptInGate.OptedIn => new AuChoiceView(read.State != CountryChoiceState.Off, read.State, choiceEditable, gate),
            AuOptInGate.Unverifiable => new AuChoiceView(false, read.State, choiceEditable && activation.State != CountryChoiceState.UnknownVersion, gate),
            _ => new AuChoiceView(false, read.State, choiceEditable, gate),
        };
    }

    public AuReadinessSnapshot? ReadAuReadiness(bool masterKeyUnavailable)
    {
        if (!AuOffered) return null;

        var activation = _activation!.Load(AustraliaId).State;
        var gate = AuOptInGateRules.Resolve(activation);
        CountryChoiceState? choice = gate == AuOptInGate.OptedIn ? _store.Load(AustraliaId).State : null;
        return new AuReadinessSnapshot(gate, activation, choice, masterKeyUnavailable);
    }
}
