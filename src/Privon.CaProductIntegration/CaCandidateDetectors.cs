using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.CaProductIntegration;

// PRIVON 0.4.5 (CA-WP01). The eight Canada detectors, as product IDetector implementations. Each states its identity, rank and evidence EXPLICITLY
// (DETECTOR_MUST_STAMP_IDENTITY); the id/rank pairs are the ones the frozen registry table lists for the Canada pack. None of them registers or activates anything by
// existing: a pipeline contains them only because CaGatedOptInOwner put them there after the user's explicit activation.
//
// An exception from a core (a regex timeout) is never caught here: a scan that failed must not look like "nothing found".

public abstract class CaCandidateDetectorBase : IDetector
{
    private readonly PiiType _type;

    private protected CaCandidateDetectorBase(string name, PiiType type, string id, int rank)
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

    // No authority data: a Canada detector is ready or it does not exist. Stated, never defaulted.
    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private protected abstract IReadOnlyList<CaHit> Scan(string rawText);

    // An address the REAL Global e-mail detector reports is a candidate of its own (Level 2) and the shared resolver never lets two candidates overlap. So that a Canada value
    // that overlaps one neither loses the rest of the address nor weakens its own level, see GlobalEmailAddressSpans: a LEVEL 3 value keeps its level and covers the whole address (the
    // value together with every address that overlaps it); a lower value keeps only the part outside the address. Where the Global detector reports no address, the value is
    // returned as it is.

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.ReadWithoutZeroWidth(DetectInText);
    }

    private IReadOnlyList<DetectionCandidate> DetectInText(DetectionContext context)
    {

        // Raw UTF-16 coordinates throughout: this pack folds nothing, so a hit IS a raw span.
        string text = context.View.RawTextWithPlainBlanks;
        var hits = Scan(text);
        var candidates = new List<DetectionCandidate>(hits.Count);
        DetectionCandidate Make(CaHit hit, int start, int length) => new(
            _type,
            new RawSpan(start, length),
            hit.Level,
            hit.Confidence,
            new CanonicalValue(_type, CaPatterns.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
            Name,
            DetectorId: Id,
            Evidence: hit.Evidence,
            ResolutionRank: ResolutionRank);

        // Level 3 values that overlap an address are widened to cover it; two values of this detector in one address (or in two addresses one value spans) would then be two
        // candidates of the same detector with the same span or an overlapping one, tied on every key, which the shared resolver refuses (and the whole scan with it). They are
        // merged into ONE candidate (the first value's identity) over the union of their spans: the whole address is covered either way.
        // A LEVEL 3 value that overlaps an address the REAL Global e-mail detector reports covers the whole address (the value together with the address): a category setting,
        // a trusted target or a user exception for e-mail cannot then weaken it, and no part of the address stays in clear next to it. Two such values of this detector in one
        // address would be two candidates with the same span, tied on every key, which the shared resolver refuses (and the whole scan with it): they are merged into ONE candidate
        // (the first value's identity) over the union of their spans.
        List<(int Start, int End, CaHit Hit)>? widened = null;
        var below = new List<CaHit>();
        foreach (var hit in hits)
        {
            if (hit.Level != RiskLevel.Level3)
            {
                below.Add(hit);
                continue;
            }

            var (start, length) = GlobalEmailAddressSpans.Widen(context, hit.Start, hit.Length);
            (widened ??= []).Add((start, start + length, hit));
        }

        // A value below Level 3 that only PARTLY overlaps an address stays whole and the rest of the address becomes an e-mail value of its own (see GlobalEmailAddressSpans); the
        // other cases keep the part outside the address, or the whole value where no address overlaps it.
        foreach (var piece in GlobalEmailAddressSpans.PlanBelowLevel3(context, [.. below.Select(h => (h.Start, h.Length, h.Level))], ResolutionRank))
        {
            var hit = below[piece.HitIndex];
            if (piece.Kind == GlobalEmailAddressSpans.PieceKind.Value) candidates.Add(Make(hit, piece.Start, piece.Length));
            else
                candidates.Add(new DetectionCandidate(PiiType.Email, new RawSpan(piece.Start, piece.Length), RiskLevel.Level2, hit.Confidence,
                    new CanonicalValue(PiiType.Email, CaPatterns.Sanitize(text.Substring(piece.Start, piece.Length))), Name, DetectorId: Id, Evidence: hit.Evidence, ResolutionRank: ResolutionRank));
        }

        if (widened is not null)
        {
            widened.Sort(static (x, y) => x.Start != y.Start ? x.Start.CompareTo(y.Start) : x.End.CompareTo(y.End));
            var (from, to, first) = widened[0];
            for (int i = 1; i < widened.Count; i++)
            {
                if (widened[i].Start < to)
                {
                    to = Math.Max(to, widened[i].End);
                    continue;
                }

                candidates.Add(Make(first, from, to - from));
                (from, to, first) = widened[i];
            }

            candidates.Add(Make(first, from, to - from));
        }

        // None of this detector's candidates may tie with another of its own (same level and length, overlapping): the shared resolver refuses such a tie and the whole scan with it.
        return GlobalEmailAddressSpans.RemoveSameLevelTies(candidates, context.View.RawTextWithPlainBlanks);
    }
}

public sealed class CaSinCandidateDetector() : CaCandidateDetectorBase("CaSinCandidateDetector", PiiType.CaSocialInsurance, "ca.sin", 46)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaSin.Scan(rawText);
}

public sealed class CaHealthCardCandidateDetector() : CaCandidateDetectorBase("CaHealthCardCandidateDetector", PiiType.CaHealthCard, "ca.health_card", 153)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaHealthCard.Scan(rawText);
}

public sealed class CaPassportCandidateDetector() : CaCandidateDetectorBase("CaPassportCandidateDetector", PiiType.CaPassport, "ca.passport", 172)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaPassport.Scan(rawText);
}

public sealed class CaDrivingLicenceCandidateDetector() : CaCandidateDetectorBase("CaDrivingLicenceCandidateDetector", PiiType.CaDrivingLicence, "ca.driver_licence", 173)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaDrivingLicence.Scan(rawText);
}

public sealed class CaBankAccountCandidateDetector() : CaCandidateDetectorBase("CaBankAccountCandidateDetector", PiiType.BankAccount, "ca.bank_account", 191)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaBankAccount.Scan(rawText);
}

public sealed class CaPhoneCandidateDetector() : CaCandidateDetectorBase("CaPhoneCandidateDetector", PiiType.Phone, "ca.phone", 319)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaPhone.Scan(rawText);
}

public sealed class CaAddressCandidateDetector() : CaCandidateDetectorBase("CaAddressCandidateDetector", PiiType.Address, "ca.address", 339)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaAddress.Scan(rawText);
}

public sealed class CaNameCandidateDetector() : CaCandidateDetectorBase("CaNameCandidateDetector", PiiType.Name, "ca.name", 359)
{
    private protected override IReadOnlyList<CaHit> Scan(string rawText) => CaName.Scan(rawText);
}

public static class CaIntegrationCandidates
{
    public static IReadOnlyList<DetectorId> DetectorIds { get; } = Array.AsReadOnly(
    [
        DetectorId.Create("ca.sin"),
        DetectorId.Create("ca.passport"),
        DetectorId.Create("ca.health_card"),
        DetectorId.Create("ca.driver_licence"),
        DetectorId.Create("ca.bank_account"),
        DetectorId.Create("ca.phone"),
        DetectorId.Create("ca.address"),
        DetectorId.Create("ca.name"),
    ]);

    public static IReadOnlyList<IDetector> CreateDetectors() => Array.AsReadOnly<IDetector>(
    [
        new CaSinCandidateDetector(),
        new CaPassportCandidateDetector(),
        new CaHealthCardCandidateDetector(),
        new CaDrivingLicenceCandidateDetector(),
        new CaBankAccountCandidateDetector(),
        new CaPhoneCandidateDetector(),
        new CaAddressCandidateDetector(),
        new CaNameCandidateDetector(),
    ]);
}
