using Privon.Detection;

namespace Privon.JpProductIntegration;

// PRIVON 0.4.1 (041-JP-WP01). The eight Japan detectors, as product IDetector implementations. Each states its identity, rank and evidence EXPLICITLY
// (DETECTOR_MUST_STAMP_IDENTITY); the id/rank pairs are the ones the frozen registry table now lists for the Japan pack. None of them registers or activates
// anything by existing: a pipeline contains them only because JpGatedOptInOwner put them there after the user's explicit activation.
//
// An exception from a core (a regex timeout, an out-of-range span) is never caught here: a scan that failed must not look like "nothing found".

public abstract class JpCandidateDetectorBase : IDetector
{
    private readonly PiiType _type;

    private protected JpCandidateDetectorBase(string name, PiiType type, string id, int rank)
    {
        Name = name;
        _type = type;
        Id = DetectorId.Create(id);
        ResolutionRank = rank;
    }

    public string Name { get; }

    public PiiType PiiType => _type;

    public DetectorId Id { get; }

    public int ResolutionRank { get; }

    // No authority data: a Japan detector is ready or it does not exist. Stated, never defaulted.
    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private protected abstract IReadOnlyList<JpHit> Scan(string normalizedText);

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Japan-private folding with an exact map back to raw UTF-16 positions (see JpText); the shared NormalizedView is not read.
        var text = JpText.For(context.View.RawTextWithPlainBlanks);
        var hits = Scan(text.Folded);
        var candidates = new List<DetectionCandidate>(hits.Count);
        foreach (var hit in hits)
        {
            candidates.Add(new DetectionCandidate(
                _type,
                text.ToRaw(hit.Start, hit.Length),
                hit.Level,
                hit.Confidence,
                new CanonicalValue(_type, JpText.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
                Name,
                DetectorId: Id,
                Evidence: hit.Evidence,
                ResolutionRank: ResolutionRank));
        }

        return candidates;
    }
}

/// <summary>jp.my_number (rank 35, Level 3): a labelled 12-digit My Number whose check digit is valid.</summary>
public sealed class JpMyNumberCandidateDetector() : JpCandidateDetectorBase("JpMyNumberCandidateDetector", PiiType.JpMyNumber, "jp.my_number", 35)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpMyNumber.Scan(text);
}

/// <summary>jp.passport (rank 160, Level 3): a labelled 2-letter + 7-digit passport number.</summary>
public sealed class JpPassportCandidateDetector() : JpCandidateDetectorBase("JpPassportCandidateDetector", PiiType.JpPassport, "jp.passport", 160)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpPassportCore.Scan(text);
}

/// <summary>jp.driver_license (rank 36, Level 3): a labelled 12-digit driver's licence number.</summary>
public sealed class JpDriverLicenseCandidateDetector() : JpCandidateDetectorBase("JpDriverLicenseCandidateDetector", PiiType.JpDriverLicense, "jp.driver_license", 36)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpDriverLicenseCore.Scan(text);
}

/// <summary>jp.residence_card (rank 180, Level 3): a labelled residence card number (2 letters, 8 digits, 2 letters).</summary>
public sealed class JpResidenceCardCandidateDetector() : JpCandidateDetectorBase("JpResidenceCardCandidateDetector", PiiType.JpResidenceCard, "jp.residence_card", 180)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpResidenceCardCore.Scan(text);
}

/// <summary>jp.bank_account (rank 190, Level 3): a labelled 7-digit account number.</summary>
public sealed class JpBankAccountCandidateDetector() : JpCandidateDetectorBase("JpBankAccountCandidateDetector", PiiType.BankAccount, "jp.bank_account", 190)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpBankAccountCore.Scan(text);
}

/// <summary>jp.phone (rank 315, Level 2): mobile / IP-phone / fixed-line numbers in the numbering plan's shapes, with or without +81.</summary>
public sealed class JpPhoneCandidateDetector() : JpCandidateDetectorBase("JpPhoneCandidateDetector", PiiType.Phone, "jp.phone", 315)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpPhoneCore.Scan(text);
}

/// <summary>jp.address (rank 335, Level 2): prefecture + municipality + house number (an optional postal code and building tail are included).</summary>
public sealed class JpAddressCandidateDetector() : JpCandidateDetectorBase("JpAddressCandidateDetector", PiiType.Address, "jp.address", 335)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpAddressCore.Scan(text);
}

/// <summary>jp.name (rank 355): a labelled personal name; Level 2 for the specific labels, Level 1 for the generic ones.</summary>
public sealed class JpNameCandidateDetector() : JpCandidateDetectorBase("JpNameCandidateDetector", PiiType.Name, "jp.name", 355)
{
    private protected override IReadOnlyList<JpHit> Scan(string text) => JpNameCore.Scan(text);
}

/// <summary>The Japan pack's identities and detectors. Registers nothing.</summary>
public static class JpIntegrationCandidates
{
    /// <summary>The eight approved identities, as LITERALS (never derived from the factory output, so the pack scope cannot shrink with it).</summary>
    public static IReadOnlyList<DetectorId> DetectorIds { get; } = Array.AsReadOnly(
    [
        DetectorId.Create("jp.my_number"), DetectorId.Create("jp.passport"), DetectorId.Create("jp.driver_license"), DetectorId.Create("jp.residence_card"),
        DetectorId.Create("jp.bank_account"), DetectorId.Create("jp.phone"), DetectorId.Create("jp.address"), DetectorId.Create("jp.name"),
    ]);

    public static IReadOnlyList<IDetector> CreateDetectors() => Array.AsReadOnly<IDetector>(
    [
        new JpMyNumberCandidateDetector(), new JpPassportCandidateDetector(), new JpDriverLicenseCandidateDetector(), new JpResidenceCardCandidateDetector(),
        new JpBankAccountCandidateDetector(), new JpPhoneCandidateDetector(), new JpAddressCandidateDetector(), new JpNameCandidateDetector(),
    ]);
}
