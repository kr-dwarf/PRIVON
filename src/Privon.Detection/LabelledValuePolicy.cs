using Privon.Core;

namespace Privon.Detection;

/// <summary>
/// PRIVON 0.6.1 (B4) -- a weakly labelled Korean name or address never holds back what would be rewritten without it. Any value waiting for a decision keeps the whole
/// text as it was copied, so a form like "성함 …" above a phone number would leave that number unprotected until the question is answered. Where something in the same
/// text is rewritten at once, the weak name or address is rewritten with it; where nothing is, it is still asked about.
///
/// It runs after every other stage of the policy, so a value the user trusts, has made an exception or has switched off is no reason to stop asking, and a switched-off
/// name or address category has already left these candidates alone.
/// </summary>
public static class LabelledValuePolicy
{
    public static IReadOnlyList<CandidatePolicyDecision> Apply(IReadOnlyList<CandidatePolicyDecision> decisions)
    {
        ArgumentNullException.ThrowIfNull(decisions);

        if (!decisions.Any(d => d.Disposition == CandidateDisposition.Protect) || !decisions.Any(IsWeakAndLabelled)) return decisions;

        return [.. decisions.Select(d => IsWeakAndLabelled(d) ? d with { Disposition = CandidateDisposition.Protect } : d)];
    }

    private static bool IsWeakAndLabelled(CandidatePolicyDecision decision) =>
        decision.Disposition == CandidateDisposition.NeedsDecision
        && decision.Candidate.Candidate.RiskLevel == RiskLevel.Level1
        && KoreanLabelledValues.Is(decision.Candidate.Candidate);
}
