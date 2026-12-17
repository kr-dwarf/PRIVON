using Privon.Core;
using Privon.Detection;
using Privon.Detection.Detectors;

namespace Privon.BrProductIntegration;

// PRIVON 0.4.3 (BR-WP01). The twelve Brazil detectors, as product IDetector implementations. Each states its identity, rank and evidence EXPLICITLY
// (DETECTOR_MUST_STAMP_IDENTITY); the id/rank pairs are the ones the frozen registry table lists for the Brazil pack. None of them registers or activates anything by
// existing: a pipeline contains them only because BrGatedOptInOwner put them there after the user's explicit activation.
//
// An exception from a core (a regex timeout) is never caught here: a scan that failed must not look like "nothing found".

public abstract class BrCandidateDetectorBase : IDetector
{
    private readonly PiiType _type;

    private protected BrCandidateDetectorBase(string name, PiiType type, string id, int rank)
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

    // No authority data: a Brazil detector is ready or it does not exist. Stated, never defaulted.
    public DetectorReadinessState Readiness => DetectorReadinessState.Ready;

    private protected abstract IReadOnlyList<BrHit> Scan(string rawText);

    public IReadOnlyList<DetectionCandidate> Detect(DetectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Raw UTF-16 coordinates throughout: this pack folds nothing, so a hit IS a raw span.
        var hits = Scan(context.View.RawText);
        var candidates = new List<DetectionCandidate>(hits.Count);
        DetectionCandidate Make(BrHit hit, int start, int length) => new(
            _type,
            new RawSpan(start, length),
            hit.Level,
            hit.Confidence,
            new CanonicalValue(_type, BrPatterns.Sanitize(hit.Canonical)),     // always a valid scalar sequence: an invalid one would fail the whole scan in the shared resolver
            Name,
            DetectorId: Id,
            Evidence: hit.Evidence,
            ResolutionRank: ResolutionRank);

        // A LEVEL 3 value that overlaps an address the REAL Global e-mail detector reports covers the whole address (the value together with the address): a category setting,
        // a trusted target or a user exception for e-mail cannot then weaken it, and no part of the address stays in clear next to it. Two such values of this detector in one
        // address would be two candidates with the same span, tied on every key, which the shared resolver refuses (and the whole scan with it): they are merged into ONE candidate
        // (the first value's identity) over the union of their spans. A value below Level 3 keeps only the part outside an address that overlaps it (the address covers the rest),
        // so that neither is left half in clear; where no address overlaps it, it is returned whole.
        List<(int Start, int End, BrHit Hit)>? widened = null;
        string text = context.View.RawText;
        var remainders = new HashSet<(int, int)>();
        var pendingRemainders = new List<(BrHit Hit, int Start, int Length)>();
        var coverSpans = new List<(int Start, int End, int Number)>();
        CoverIndex? coverIndex = null;
        List<(BrHit Hit, int Start, int Length, int Number)>? fallbacks = null;
        int hitNumber = 0;
        foreach (var hit in hits)
        {
            if (hit.Level == RiskLevel.Level3)
            {
                var (start, length) = GlobalEmailAddressSpans.Widen(context, hit.Start, hit.Length);
                (widened ??= []).Add((start, start + length, hit));
                continue;
            }

            var cover = GlobalEmailAddressSpans.CoverBelowLevel3(context, hit.Start, hit.Length, hit.Level, ResolutionRank);
            foreach (var (start, length) in cover.Values)
            {
                candidates.Add(Make(hit, start, length));
                coverSpans.Add((start, start + length, hitNumber));
            }

            // The whole (or widened) value can still lose to ANOTHER candidate of its overlap group; the part of the value outside the addresses is kept next to it as a fallback (it
            // is shorter than the cover and has the same rank, so it only survives when the cover itself is suppressed).
            if (cover.EmailRemainders.Count > 0 || cover.Values.Count != 1 || cover.Values[0] != (hit.Start, hit.Length))
            {
                var outside = GlobalEmailAddressSpans.OutsideParts(context, hit.Start, hit.Length);
                foreach (var (start, length) in outside)
                {
                    if (!cover.Values.Contains((start, length))) (fallbacks ??= []).Add((hit, start, length, hitNumber));
                }
            }

            hitNumber++;
            foreach (var (start, length) in cover.EmailRemainders)
            {
                // The part of an address outside a value that partly overlaps it is an e-mail value of its own: the e-mail setting decides it, never the protected range of the value.
                // (Collected here and emitted below, outside every value this detector covers.)
                if (remainders.Add((start, length))) pendingRemainders.Add((hit, start, length));
            }

            // The whole (or widened) value can still lose to ANOTHER candidate of its overlap group; the part of the value outside the addresses is kept next to it as a fallback (it
            // is shorter than the cover and has the same rank, so it only survives when the cover itself is suppressed).
            if (cover.EmailRemainders.Count > 0 || cover.Values.Count != 1 || cover.Values[0] != (hit.Start, hit.Length))
            {
                var outside = GlobalEmailAddressSpans.OutsideParts(context, hit.Start, hit.Length);
                foreach (var (start, length) in outside)
                {
                    if (!cover.Values.Contains((start, length))) (fallbacks ??= []).Add((hit, start, length, hitNumber));
                }
            }

            hitNumber++;
            foreach (var (start, length) in cover.EmailRemainders)
            {
                // The part of an address outside a value that partly overlaps it is an e-mail value of its own: the e-mail setting decides it, never the protected range of the value.
                if (remainders.Add((start, length)))
                    candidates.Add(new DetectionCandidate(PiiType.Email, new RawSpan(start, length), RiskLevel.Level2, hit.Confidence,
                        new CanonicalValue(PiiType.Email, BrPatterns.Sanitize(context.View.RawText.Substring(start, length))), Name, DetectorId: Id, Evidence: hit.Evidence, ResolutionRank: ResolutionRank));
            }
        }

        foreach (var (hit, start, length) in pendingRemainders)
        {
            // The e-mail part outside EVERY value of this detector (a part inside another of its values is that value's: two candidates of one detector must not cover the same text).
            var free = new List<(int Start, int End)> { (start, start + length) };
            coverIndex ??= new CoverIndex(coverSpans);
            foreach (var (cs, ce, _) in coverIndex.Overlapping(start, start + length))
            {
                var next = new List<(int Start, int End)>(free.Count + 1);
                foreach (var (fs, fe) in free)
                {
                    if (ce <= fs || fe <= cs) { next.Add((fs, fe)); continue; }
                    if (fs < cs) next.Add((fs, cs));
                    if (ce < fe) next.Add((ce, fe));
                }

                free = next;
            }

            foreach (var (fs, fe) in free)
            {
                string piece = text.Substring(fs, fe - fs).Trim();
                if (piece.Count(char.IsLetterOrDigit) < 3) continue;
                int lead = text.Substring(fs, fe - fs).Length - text.Substring(fs, fe - fs).TrimStart().Length;
                candidates.Add(new DetectionCandidate(PiiType.Email, new RawSpan(fs + lead, piece.Length), RiskLevel.Level2, hit.Confidence,
                    new CanonicalValue(PiiType.Email, BrPatterns.Sanitize(piece)), Name, DetectorId: Id, Evidence: hit.Evidence, ResolutionRank: ResolutionRank));
            }
        }

        if (fallbacks is not null)
        {
            var emitted = new HashSet<(int, int)>();
            foreach (var (hit, start, length, number) in fallbacks)
            {
                // Not where ANOTHER hit's cover lies (two candidates of one detector never overlap with equal keys), and once per span.
                coverIndex ??= new CoverIndex(coverSpans);
                if (coverIndex.Overlapping(start, start + length).Any(c => c.Number != number)) continue;
                if (emitted.Add((start, length))) candidates.Add(Make(hit, start, length));
            }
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
        return GlobalEmailAddressSpans.RemoveSameLevelTies(candidates, context.View.RawText);
    }
}

public sealed class BrCpfCandidateDetector() : BrCandidateDetectorBase("BrCpfCandidateDetector", PiiType.BrCpf, "br.cpf", 31)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrCpf.Scan(rawText);
}

public sealed class BrCnpjCandidateDetector() : BrCandidateDetectorBase("BrCnpjCandidateDetector", PiiType.BrCnpj, "br.cnpj", 32)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrCnpj.Scan(rawText);
}

public sealed class BrCnsCandidateDetector() : BrCandidateDetectorBase("BrCnsCandidateDetector", PiiType.BrHealthNumber, "br.cns", 33)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrCns.Scan(rawText);
}

public sealed class BrPisCandidateDetector() : BrCandidateDetectorBase("BrPisCandidateDetector", PiiType.BrSocialNumber, "br.pis", 34)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrPis.Scan(rawText);
}

public sealed class BrCnhCandidateDetector() : BrCandidateDetectorBase("BrCnhCandidateDetector", PiiType.BrDrivingLicence, "br.cnh", 167)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrCnh.Scan(rawText);
}

public sealed class BrRgCandidateDetector() : BrCandidateDetectorBase("BrRgCandidateDetector", PiiType.BrIdentityCard, "br.rg", 168)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrRg.Scan(rawText);
}

public sealed class BrPassportCandidateDetector() : BrCandidateDetectorBase("BrPassportCandidateDetector", PiiType.BrPassport, "br.passport", 169)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrPassport.Scan(rawText);
}

public sealed class BrPixCandidateDetector() : BrCandidateDetectorBase("BrPixCandidateDetector", PiiType.BrPixKey, "br.pix", 196)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrPix.Scan(rawText);
}

public sealed class BrBankAccountCandidateDetector() : BrCandidateDetectorBase("BrBankAccountCandidateDetector", PiiType.BankAccount, "br.bank_account", 197)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrBankAccount.Scan(rawText);
}

public sealed class BrPhoneCandidateDetector() : BrCandidateDetectorBase("BrPhoneCandidateDetector", PiiType.Phone, "br.phone", 317)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrPhone.Scan(rawText);
}

public sealed class BrAddressCandidateDetector() : BrCandidateDetectorBase("BrAddressCandidateDetector", PiiType.Address, "br.address", 337)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrAddress.Scan(rawText);
}

public sealed class BrNameCandidateDetector() : BrCandidateDetectorBase("BrNameCandidateDetector", PiiType.Name, "br.name", 357)
{
    private protected override IReadOnlyList<BrHit> Scan(string rawText) => BrName.Scan(rawText);
}

public static class BrIntegrationCandidates
{
    public static IReadOnlyList<DetectorId> DetectorIds { get; } = Array.AsReadOnly(
    [
        DetectorId.Create("br.cpf"), DetectorId.Create("br.cnpj"), DetectorId.Create("br.cns"), DetectorId.Create("br.pis"), DetectorId.Create("br.cnh"),
        DetectorId.Create("br.rg"), DetectorId.Create("br.passport"), DetectorId.Create("br.pix"), DetectorId.Create("br.bank_account"), DetectorId.Create("br.phone"),
        DetectorId.Create("br.address"), DetectorId.Create("br.name"),
    ]);

    public static IReadOnlyList<IDetector> CreateDetectors() => Array.AsReadOnly<IDetector>(
    [
        new BrCpfCandidateDetector(), new BrCnpjCandidateDetector(), new BrCnsCandidateDetector(), new BrPisCandidateDetector(), new BrCnhCandidateDetector(),
        new BrRgCandidateDetector(), new BrPassportCandidateDetector(), new BrPixCandidateDetector(), new BrBankAccountCandidateDetector(), new BrPhoneCandidateDetector(),
        new BrAddressCandidateDetector(), new BrNameCandidateDetector(),
    ]);
}
