using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.InProductIntegration;

// PRIVON 0.4.4 (IN-WP01). The thirteen India detectors, as product IDetector implementations. Each states its identity, rank and evidence EXPLICITLY
// (DETECTOR_MUST_STAMP_IDENTITY); the id/rank pairs are the ones the frozen registry table lists for the India pack. None of them registers or activates anything by
// existing: a pipeline contains them only because InGatedOptInOwner put them there after the user's explicit activation.
//
// An exception from a core (a regex timeout) is never caught here: a scan that failed must not look like "nothing found".

public abstract class InCandidateDetectorBase : IDetector
{
    private readonly PiiType _type;

    private protected InCandidateDetectorBase(string name, PiiType type, string id, int rank)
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

    // No authority data: an India detector is ready or it does not exist. Stated, never defaulted.
    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private protected abstract IReadOnlyList<InHit> Scan(string rawText);

    // An address the REAL Global e-mail detector reports is a candidate of its own (Level 2) and the shared resolver never lets two candidates overlap. So that an India value
    // that overlaps one neither loses the rest of the address nor weakens its own level, see InEmailCover: a LEVEL 3 value keeps its level and covers the whole address (the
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
        DetectionCandidate Make(InHit hit, int start, int length) => new(
            _type,
            new RawSpan(start, length),
            hit.Level,
            hit.Confidence,
            new CanonicalValue(_type, InPatterns.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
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
        List<(int Start, int End, InHit Hit)>? widened = null;
        var below = new List<InHit>();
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
                    new CanonicalValue(PiiType.Email, InPatterns.Sanitize(text.Substring(piece.Start, piece.Length))), Name, DetectorId: Id, Evidence: hit.Evidence, ResolutionRank: ResolutionRank));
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

public sealed class InAadhaarCandidateDetector() : InCandidateDetectorBase("InAadhaarCandidateDetector", PiiType.InAadhaar, "in.aadhaar", 41)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InAadhaar.Scan(rawText);
}

public sealed class InVidCandidateDetector() : InCandidateDetectorBase("InVidCandidateDetector", PiiType.InVirtualId, "in.vid", 42)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InVid.Scan(rawText);
}

public sealed class InPanCandidateDetector() : InCandidateDetectorBase("InPanCandidateDetector", PiiType.InPan, "in.pan", 43)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InPan.Scan(rawText);
}

public sealed class InTanCandidateDetector() : InCandidateDetectorBase("InTanCandidateDetector", PiiType.InTan, "in.tan", 44)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InTan.Scan(rawText);
}

public sealed class InGstinCandidateDetector() : InCandidateDetectorBase("InGstinCandidateDetector", PiiType.InGstin, "in.gstin", 45)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InGstin.Scan(rawText);
}

public sealed class InEpicCandidateDetector() : InCandidateDetectorBase("InEpicCandidateDetector", PiiType.InVoterId, "in.epic", 152)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InEpic.Scan(rawText);
}

public sealed class InPassportCandidateDetector() : InCandidateDetectorBase("InPassportCandidateDetector", PiiType.InPassport, "in.passport", 170)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InPassport.Scan(rawText);
}

public sealed class InDlCandidateDetector() : InCandidateDetectorBase("InDlCandidateDetector", PiiType.InDrivingLicence, "in.dl", 171)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InDrivingLicence.Scan(rawText);
}

public sealed class InUpiCandidateDetector() : InCandidateDetectorBase("InUpiCandidateDetector", PiiType.InUpiId, "in.upi", 198)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InUpi.Scan(rawText);
}

public sealed class InBankAccountCandidateDetector() : InCandidateDetectorBase("InBankAccountCandidateDetector", PiiType.BankAccount, "in.bank_account", 199)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InBankAccount.Scan(rawText);
}

public sealed class InPhoneCandidateDetector() : InCandidateDetectorBase("InPhoneCandidateDetector", PiiType.Phone, "in.phone", 318)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InPhone.Scan(rawText);
}

public sealed class InAddressCandidateDetector() : InCandidateDetectorBase("InAddressCandidateDetector", PiiType.Address, "in.address", 338)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InAddress.Scan(rawText);
}

public sealed class InNameCandidateDetector() : InCandidateDetectorBase("InNameCandidateDetector", PiiType.Name, "in.name", 358)
{
    private protected override IReadOnlyList<InHit> Scan(string rawText) => InName.Scan(rawText);
}

public static class InIntegrationCandidates
{
    public static IReadOnlyList<DetectorId> DetectorIds { get; } = Array.AsReadOnly(
    [
        DetectorId.Create("in.aadhaar"),
        DetectorId.Create("in.vid"),
        DetectorId.Create("in.pan"),
        DetectorId.Create("in.tan"),
        DetectorId.Create("in.gstin"),
        DetectorId.Create("in.epic"),
        DetectorId.Create("in.passport"),
        DetectorId.Create("in.dl"),
        DetectorId.Create("in.upi"),
        DetectorId.Create("in.bank_account"),
        DetectorId.Create("in.phone"),
        DetectorId.Create("in.address"),
        DetectorId.Create("in.name"),
    ]);

    public static IReadOnlyList<IDetector> CreateDetectors() => Array.AsReadOnly<IDetector>(
    [
        new InAadhaarCandidateDetector(),
        new InVidCandidateDetector(),
        new InPanCandidateDetector(),
        new InTanCandidateDetector(),
        new InGstinCandidateDetector(),
        new InEpicCandidateDetector(),
        new InPassportCandidateDetector(),
        new InDlCandidateDetector(),
        new InUpiCandidateDetector(),
        new InBankAccountCandidateDetector(),
        new InPhoneCandidateDetector(),
        new InAddressCandidateDetector(),
        new InNameCandidateDetector(),
    ]);
}
