using Privon.Core;
using Privon.Detection;
using Xunit;

namespace Privon.Detection.Tests;

/// <summary>
/// PRIVON 0.6.1 (B4 re-review) -- a weakly labelled Korean name or address must never hold back what would otherwise be rewritten at once: any value waiting for a
/// decision keeps the whole text as it was copied. Every value below is made up.
/// </summary>
public class LabelledValuePolicyTests
{
    private static readonly DetectionPipeline Pipeline = DetectionPipeline.CreateDefault();

    private static IReadOnlyList<CandidatePolicyDecision> Decide(string text, DetectionPipeline? pipeline = null) =>
        LabelledValuePolicy.Apply(CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate((pipeline ?? Pipeline).Detect(text), [], [])));

    [Theory]
    [InlineData("성함 김하나\n연락처 010-1234-5678\n이메일 kim@example.com", 3)]
    [InlineData("| 이름 | 김하나 |\n| 전화 | 010-1234-5678 |", 2)]
    [InlineData("이름은 김하나입니다. 전화는 010-1234-5678입니다.", 2)]
    [InlineData("이름\n김하나\n전화번호\n010-1234-5678", 2)]
    [InlineData("주소: 테헤란로 152\n전화: 010-1234-5678", 2)]
    [InlineData("이름: 김하나\n주소: 테헤란로 152", 2)]
    public void WhereSomethingIsRewrittenAtOnce_TheWeakNameOrAddressGoesWithIt(string text, int values)
    {
        var decisions = Decide(text);

        Assert.Equal(values, decisions.Count);
        Assert.All(decisions, d => Assert.Equal(CandidateDisposition.Protect, d.Disposition));
    }

    [Theory]
    [InlineData("성함 김하나")]
    [InlineData("주소: 테헤란로 152")]
    [InlineData("이름은 김하나입니다.")]
    public void AloneItIsStillAsked(string text) =>
        Assert.Equal(CandidateDisposition.NeedsDecision, Assert.Single(Decide(text)).Disposition);

    // The other values that are asked about stay asked about: only the Korean labelled ones move.
    [Fact]
    public void OtherValuesKeepTheirOwnAnswer()
    {
        var decisions = Decide("성함 김하나\n37.5665,126.9780\n연락처 010-1234-5678");

        Assert.Equal(CandidateDisposition.NeedsDecision, decisions.Single(d => d.Candidate.Candidate.PiiType == PiiType.GpsCoordinate).Disposition);
        Assert.Equal(CandidateDisposition.Protect, decisions.Single(d => d.Candidate.Candidate.PiiType == PiiType.Name).Disposition);
    }

    // A value the user trusts is not rewritten, so it is no reason to rewrite the weak name without asking.
    [Fact]
    public void AValueThatIsLeftAlone_IsNoReasonToStopAsking()
    {
        var detected = Pipeline.Detect("성함 김하나\n연락처 010-1234-5678");
        var evaluated = ExceptionTrustedEvaluator.Evaluate(detected, [], [])
            .Select(e => e.Candidate.PiiType == PiiType.Phone ? e with { TrustState = TrustState.Trusted } : e).ToList();

        var decisions = LabelledValuePolicy.Apply(CandidatePolicyEvaluator.Evaluate(evaluated));

        Assert.Equal(CandidateDisposition.NeedsDecision, decisions.Single(d => d.Candidate.Candidate.PiiType == PiiType.Name).Disposition);
        Assert.Equal(CandidateDisposition.Bypass, decisions.Single(d => d.Candidate.Candidate.PiiType == PiiType.Phone).Disposition);
    }
}
