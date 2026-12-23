using Privon.Detection;

namespace Privon.UkProductIntegration;

// PRIVON 0.4.2 (042-UK-WP01). The ten United Kingdom detectors, as product IDetector implementations. Each states its identity, rank and evidence EXPLICITLY
// (DETECTOR_MUST_STAMP_IDENTITY); the id/rank pairs are the ones the frozen registry table lists for the UK pack. None of them registers or activates anything by
// existing: a pipeline contains them only because UkGatedOptInOwner put them there after the user's explicit activation.
//
// An exception from a core (a regex timeout) is never caught here: a scan that failed must not look like "nothing found".

public abstract class UkCandidateDetectorBase : IDetector
{
    private readonly PiiType _type;

    private protected UkCandidateDetectorBase(string name, PiiType type, string id, int rank)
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

    // No authority data: a UK detector is ready or it does not exist. Stated, never defaulted.
    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private protected abstract IReadOnlyList<UkHit> Scan(string rawText);

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ReadWithoutZeroWidth(DetectInText);
    }

    private IReadOnlyList<DetectionCandidate> DetectInText(DetectionContext context)
    {

        // Raw UTF-16 coordinates throughout: this pack folds nothing, so a hit IS a raw span.
        var raw = context.View.RawTextWithPlainBlanks;
        var hits = Scan(raw);
        var candidates = new List<DetectionCandidate>(hits.Count);
        foreach (var hit in hits)
        {
            candidates.Add(new DetectionCandidate(
                _type,
                new RawSpan(hit.Start, hit.Length),
                hit.Level,
                hit.Confidence,
                new CanonicalValue(_type, UkPatterns.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
                Name,
                DetectorId: Id,
                Evidence: hit.Evidence,
                ResolutionRank: ResolutionRank));
        }

        return candidates;
    }
}

public sealed class UkNinoCandidateDetector() : UkCandidateDetectorBase("UkNinoCandidateDetector", PiiType.UkNationalInsurance, "uk.nino", 37)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkNino.Scan(rawText);
}

public sealed class UkNhsNumberCandidateDetector() : UkCandidateDetectorBase("UkNhsNumberCandidateDetector", PiiType.UkHealthNumber, "uk.nhs_number", 38)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkNhsNumber.Scan(rawText);
}

public sealed class UkChiNumberCandidateDetector() : UkCandidateDetectorBase("UkChiNumberCandidateDetector", PiiType.UkHealthNumber, "uk.chi_number", 39)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkChiNumber.Scan(rawText);
}

public sealed class UkUtrCandidateDetector() : UkCandidateDetectorBase("UkUtrCandidateDetector", PiiType.UkUtr, "uk.utr", 155)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkUtr.Scan(rawText);
}

public sealed class UkPassportCandidateDetector() : UkCandidateDetectorBase("UkPassportCandidateDetector", PiiType.UkPassport, "uk.passport", 165)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkPassport.Scan(rawText);
}

public sealed class UkDrivingLicenceCandidateDetector() : UkCandidateDetectorBase("UkDrivingLicenceCandidateDetector", PiiType.UkDrivingLicence, "uk.driving_licence", 166)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkDrivingLicence.Scan(rawText);
}

public sealed class UkBankAccountCandidateDetector() : UkCandidateDetectorBase("UkBankAccountCandidateDetector", PiiType.BankAccount, "uk.bank_account", 195)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkBankAccount.Scan(rawText);
}

public sealed class UkPhoneCandidateDetector() : UkCandidateDetectorBase("UkPhoneCandidateDetector", PiiType.Phone, "uk.phone", 316)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkPhone.Scan(rawText);
}

public sealed class UkAddressCandidateDetector() : UkCandidateDetectorBase("UkAddressCandidateDetector", PiiType.Address, "uk.address", 336)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkAddress.Scan(rawText);
}

public sealed class UkNameCandidateDetector() : UkCandidateDetectorBase("UkNameCandidateDetector", PiiType.Name, "uk.name", 356)
{
    private protected override IReadOnlyList<UkHit> Scan(string rawText) => UkName.Scan(rawText);
}

public static class UkIntegrationCandidates
{
    public static IReadOnlyList<DetectorId> DetectorIds { get; } = Array.AsReadOnly(
    [
        DetectorId.Create("uk.nino"), DetectorId.Create("uk.nhs_number"), DetectorId.Create("uk.chi_number"), DetectorId.Create("uk.utr"),
        DetectorId.Create("uk.passport"), DetectorId.Create("uk.driving_licence"), DetectorId.Create("uk.bank_account"), DetectorId.Create("uk.phone"),
        DetectorId.Create("uk.address"), DetectorId.Create("uk.name"),
    ]);

    public static IReadOnlyList<IDetector> CreateDetectors() => Array.AsReadOnly<IDetector>(
    [
        new UkNinoCandidateDetector(), new UkNhsNumberCandidateDetector(), new UkChiNumberCandidateDetector(), new UkUtrCandidateDetector(),
        new UkPassportCandidateDetector(), new UkDrivingLicenceCandidateDetector(), new UkBankAccountCandidateDetector(), new UkPhoneCandidateDetector(),
        new UkAddressCandidateDetector(), new UkNameCandidateDetector(),
    ]);
}
