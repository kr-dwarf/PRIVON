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

    // An India value that starts inside, or runs out of, an address the Global e-mail detector reports is left to that address (see InEmailCover): the shared resolver prefers a
    // higher level and then more evidence over a longer span, so such a value would otherwise leave part of the address in clear. A UPI address contains an "@" by definition and is exempt.
    private protected virtual bool LowerInsideEmailAddress => true;

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Raw UTF-16 coordinates throughout: this pack folds nothing, so a hit IS a raw span.
        string text = context.View.RawText;
        var hits = Scan(text);
        var candidates = new List<DetectionCandidate>(hits.Count);
        foreach (var hit in hits)
        {
            if (LowerInsideEmailAddress && InEmailCover.LeavesToAddress(context, hit.Start, hit.Length)) continue;

            candidates.Add(new DetectionCandidate(
                _type,
                new RawSpan(hit.Start, hit.Length),
                hit.Level,
                hit.Confidence,
                new CanonicalValue(_type, InPatterns.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
                Name,
                DetectorId: Id,
                Evidence: hit.Evidence,
                ResolutionRank: ResolutionRank));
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

    private protected override bool LowerInsideEmailAddress => false;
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
/// Whether an India value is left to an address the REAL Global e-mail detector reports. The answer is the Global detector's own (its "(at)" and "(dot)" spellings, its boundary
/// rules, no length limit), never a second grammar kept here: if it reports no address there, the value is the pack's own and keeps its level. A value is left to the address when
/// it lies inside one, or overlaps one without covering it (a value that covers a whole address, such as an address line holding an e-mail, stays and covers it).
/// The detector runs at most once per scan (the context is shared by all India detectors) and the lookup is a binary search over the sorted spans.
/// </summary>
internal static class InEmailCover
{
    private static readonly EmailDetector Email = new();

    private sealed class Spans(int[] starts, int[] ends, int[] maxEndUpTo)
    {
        public int[] Starts { get; } = starts;

        public int[] Ends { get; } = ends;

        /// <summary>The largest end among the spans up to this position in the sorted order.</summary>
        public int[] MaxEndUpTo { get; } = maxEndUpTo;
    }

    private static readonly ConditionalWeakTable<DetectionContext, Spans> Cache = new();

    public static bool LeavesToAddress(DetectionContext context, int start, int length)
    {
        var spans = Cache.GetValue(context, Build);
        if (spans.Starts.Length == 0) return false;
        int end = start + length;

        // (1) an address that starts before the value and reaches into it
        int before = LastStartingBefore(spans.Starts, start);
        if (before >= 0 && spans.MaxEndUpTo[before] > start) return true;

        // (2) an address that starts inside the value and runs past its end
        for (int i = before + 1; i < spans.Starts.Length && spans.Starts[i] < end; i++)
        {
            if (spans.Ends[i] > end) return true;
        }

        return false;
    }

    /// <summary>The last index whose start is below <paramref name="position"/>, or -1.</summary>
    private static int LastStartingBefore(int[] starts, int position)
    {
        int lo = 0, hi = starts.Length - 1, last = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            if (starts[mid] < position) { last = mid; lo = mid + 1; }
            else hi = mid - 1;
        }

        return last;
    }

    private static Spans Build(DetectionContext context)
    {
        var found = Email.Detect(context).Select(c => (c.Span.Start, c.Span.End)).OrderBy(x => x.Start).ToArray();
        var starts = new int[found.Length];
        var ends = new int[found.Length];
        var maxEnd = new int[found.Length];
        int running = 0;
        for (int i = 0; i < found.Length; i++)
        {
            starts[i] = found[i].Start;
            ends[i] = found[i].End;
            running = Math.Max(running, found[i].End);
            maxEnd[i] = running;
        }

        return new Spans(starts, ends, maxEnd);
    }
}
