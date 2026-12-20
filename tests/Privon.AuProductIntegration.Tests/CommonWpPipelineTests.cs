using Privon.BrProductIntegration;
using Privon.CaProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;

namespace Privon.AuProductIntegration.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.7, COMMON-WP01). The shipped owner chain with the named packs on (fake choice and activation sources: no store, no DPAPI), through the real pipeline: where a value
// of the U.S. or U.K. pack meets an e-mail address, what was protected before is still protected, and the cases the decisions D1, D2 and D2b describe are protected.
public sealed class CommonWpPipelineTests
{
    private sealed class Choice : ICountrySettingSource
    {
        public CountrySettingObservation Value = CountrySettingObservation.Missing;
        public CountrySettingObservation Read() => Value;
    }

    private sealed class Activation : IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource, IAuActivationSource
    {
        public CountryChoiceState Value = CountryChoiceState.Missing;
        public CountryChoiceState Read() => Value;
    }

    private static DetectionPipeline Pipeline(params string[] packs)
    {
        string[] names = ["us", "jp", "uk", "br", "in", "ca", "au"];
        var c = new Choice[7];
        var a = new Activation[7];
        for (int i = 0; i < 7; i++)
        {
            c[i] = new Choice();
            a[i] = new Activation();
            if (packs.Contains(names[i])) { c[i].Value = CountrySettingObservation.AuthenticatedOn; a[i].Value = CountryChoiceState.On; }
        }

        var us = UsGatedOptInOwner.Create(c[0], a[0], UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, c[0], c[1], a[1]);
        var uk = UkGatedOptInOwner.Create(us, jp, c[0], c[1], c[2], a[2]);
        var br = BrGatedOptInOwner.Create(us, jp, uk, c[0], c[1], c[2], c[3], a[3]);
        var inOwner = InGatedOptInOwner.Create(us, jp, uk, br, c[0], c[1], c[2], c[3], c[4], a[4]);
        var ca = CaGatedOptInOwner.Create(us, jp, uk, br, inOwner, c[0], c[1], c[2], c[3], c[4], c[5], a[5]);
        return AuGatedOptInOwner.Create(us, jp, uk, br, inOwner, ca, c[0], c[1], c[2], c[3], c[4], c[5], c[6], a[6]).CurrentPipeline();
    }

    private static readonly string[] All = ["us", "jp", "uk", "br", "in", "ca", "au"];

    private static bool[] Covered(DetectionPipeline pipeline, string text)
    {
        var covered = new bool[text.Length];
        foreach (var c in pipeline.Detect(text).Candidates)
            for (int i = c.Span.Start; i < c.Span.End; i++) covered[i] = true;
        return covered;
    }

    // ---- review (Opus): a U.K. phone that reaches into an obfuscated address that also holds another Global value
    [Theory]
    [InlineData("Tel: 020 7946 0123(at)010-1234-5678.uk", "0123(at)010-1234-5678.uk")]
    [InlineData("Tel: 020 7946 0123(at)010-1234-5678.Tel: 020 7946 0123", "0123(at)010-1234-5678.")]
    public void AUkPhoneThatReachesIntoAnAddressHoldingAGlobalPhone_NeverLeavesTheAddressLessProtectedThanBefore(string text, string address)
    {
        foreach (var packs in new[] { new[] { "uk" }, All })
        {
            var covered = Covered(Pipeline(packs), text);
            int at = text.IndexOf(address, StringComparison.Ordinal);
            for (int i = at; i < at + address.Length; i++) Assert.True(covered[i], $"[{string.Join(',', packs)}] character {i} ('{text[i]}') of [{text}] is not covered");
        }
    }

    // ---- D2 with the real detectors
    [Theory]
    [InlineData("uk", "Tel: 020 7946 0123@mail.test", "020 7946 0123")]
    [InlineData("us", "Tel: (212) 555-1212@mail.test", "(212) 555-1212")]
    public void AValueThatReachesIntoALongerAddress_IsProtectedWholeAsTheValue(string pack, string text, string value)
    {
        var candidates = Pipeline(pack).Detect(text).Candidates;
        int at = text.IndexOf(value, StringComparison.Ordinal);

        Assert.Contains(candidates, c => c.PiiType == PiiType.Phone && c.Span.Start <= at && c.Span.End >= at + value.Length);
        var covered = Covered(Pipeline(pack), text);
        for (int i = at; i < text.Length; i++) Assert.True(covered[i], $"character {i} of [{text}] is not covered");
    }

    // ---- D1 with the real detectors
    [Theory]
    [InlineData("uk")]
    [InlineData("in")]
    [InlineData("ca")]
    [InlineData("au")]
    [InlineData("us,jp,uk,br,in,ca")]
    public void ASurnameThatStartsWithAParticle_IsOneNameCandidate(string packs)
    {
        const string text = "Surname: van der Berg";
        var names = Pipeline(packs.Split(',')).Detect(text).Candidates.Where(c => c.PiiType == PiiType.Name).ToList();

        var one = Assert.Single(names);
        Assert.Equal("van der Berg", text.Substring(one.Span.Start, one.Span.Length));
    }
}
