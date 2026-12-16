using System.Runtime.CompilerServices;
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

        // Raw UTF-16 coordinates throughout: this pack folds nothing, so a hit IS a raw span.
        string text = context.View.RawText;
        var hits = Scan(text);
        var candidates = new List<DetectionCandidate>(hits.Count);
        foreach (var hit in hits)
        {
            foreach (var (start, length) in InEmailCover.Cover(context, hit.Start, hit.Length, hit.Level))
            {
                candidates.Add(new DetectionCandidate(
                    _type,
                    new RawSpan(start, length),
                    hit.Level,
                    hit.Confidence,
                    new CanonicalValue(_type, InPatterns.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
                    Name,
                    DetectorId: Id,
                    Evidence: hit.Evidence,
                    ResolutionRank: ResolutionRank));
            }
        }

        return candidates;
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

/// <summary>
/// What range an India value covers where an address the REAL Global e-mail detector reports overlaps it (the detector's own answer, see
/// <see cref="GlobalEmailAddressSpans"/>, never a second grammar kept here). Where it reports no address the value is returned whole with its level. The shared resolver prefers a
/// higher level and then more evidence over a longer span and never lets two candidates overlap, so a value that overlaps an address would otherwise cost either the rest of the
/// address or part of the value's own characters.
/// LEVEL 3 values keep their level, and no category setting, trusted target or user exception may weaken it: the value covers the whole address (the value together with every
/// address that overlaps it), so that no part of it stays in clear and the copy still counts as holding a Level 3 value. Lower values: one wholly inside an address is left to it
/// (the address covers it); one that contains a whole address stays whole; one that only overlaps an address keeps the part OUTSIDE the address, so that the address and the rest of
/// the value are both covered.
/// </summary>
internal static class InEmailCover
{
    public static IReadOnlyList<(int Start, int Length)> Cover(DetectionContext context, int start, int length, RiskLevel level)
    {
        if (level == RiskLevel.Level3) return [GlobalEmailAddressSpans.Widen(context, start, length)];
        return Outside(context, start, length);
    }

    private static IReadOnlyList<(int Start, int Length)> Outside(DetectionContext context, int start, int length)
    {
        int end = start + length;
        var whole = new[] { (start, length) };
        var overlapping = GlobalEmailAddressSpans.Overlapping(context, start, end);
        if (overlapping.Count == 0) return whole;

        foreach (var (s, e) in overlapping)
        {
            if (start <= s && e <= end && !(s == start && e == end)) return whole;     // the value covers a whole address: it stays whole
        }

        string text = context.View.RawText;
        var result = new List<(int, int)>(2);
        int at = start;
        foreach (var (s, e) in overlapping)
        {
            if (s > at) AddTrimmed(result, text, at, Math.Min(s, end));
            at = Math.Max(at, e);
            if (at >= end) break;
        }

        if (at < end) AddTrimmed(result, text, at, end);
        return result;
    }

    /// <summary>Adds a remaining part of a value without the blanks around it (the blank between a value and an address stays in the text).</summary>
    private static void AddTrimmed(List<(int, int)> result, string text, int from, int to)
    {
        while (from < to && char.IsWhiteSpace(text[from])) from++;
        while (to > from && char.IsWhiteSpace(text[to - 1])) to--;

        // A remainder of fewer than three letters or digits (a country code "+91", a single initial) is not a value of its own: the address beside it covers the identifying part.
        int significant = 0;
        for (int i = from; i < to && significant < 3; i++)
        {
            if (char.IsLetterOrDigit(text[i])) significant++;
        }

        if (significant >= 3) result.Add((from, to - from));
    }
}
