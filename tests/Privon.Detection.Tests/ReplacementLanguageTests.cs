using Privon.Core;
using Privon.Detection;

namespace Privon.Detection.Tests;

// PRIVON 0.4.9 -- the replacement DISPLAY language. It changes only the text that is written; identity (family + occurrence), numbering and the canonical
// contract token stay language neutral. All values are synthetic.
public class ReplacementLanguageTests
{
    public static TheoryData<ReplacementLanguage> Languages()
    {
        var data = new TheoryData<ReplacementLanguage>();
        foreach (var language in Enum.GetValues<ReplacementLanguage>()) data.Add(language);
        return data;
    }

    private static string TokenFor(PiiType type, ReplacementLanguage language) =>
        new AliasMap(language).GetOrAdd(new CanonicalValue(type, "synthetic-value")).Value;

    [Fact]
    public void ThereAreExactlyThreeLanguages() =>
        Assert.Equal(
            [ReplacementLanguage.ContractDefault, ReplacementLanguage.English, ReplacementLanguage.Japanese],
            Enum.GetValues<ReplacementLanguage>());

    [Theory]
    [InlineData(PiiType.Phone, "[전화번호1]", "[PHONE1]", "[電話番号1]")]
    [InlineData(PiiType.Email, "[이메일1]", "[EMAIL1]", "[メール1]")]
    [InlineData(PiiType.ResidentRegistrationNumber, "[주민등록번호1]", "[RRN1]", "[住民登録番号1]")]
    [InlineData(PiiType.CardNumber, "[카드번호1]", "[CARD1]", "[カード番号1]")]
    [InlineData(PiiType.BankAccountNumber, "[계좌번호1]", "[ACCOUNT1]", "[口座番号1]")]
    [InlineData(PiiType.BankAccount, "[계좌1]", "[BANK-ACCOUNT1]", "[銀行口座1]")]
    [InlineData(PiiType.Secret, "[비밀정보1]", "[SECRET1]", "[秘密情報1]")]
    [InlineData(PiiType.IpAddress, "[IP주소1]", "[IP-ADDRESS1]", "[IPアドレス1]")]
    [InlineData(PiiType.MacAddress, "[MAC주소1]", "[MAC-ADDRESS1]", "[MACアドレス1]")]
    [InlineData(PiiType.GpsCoordinate, "[GPS좌표1]", "[GPS1]", "[GPS座標1]")]
    [InlineData(PiiType.Name, "[이름1]", "[NAME1]", "[氏名1]")]
    [InlineData(PiiType.Address, "[주소1]", "[ADDRESS1]", "[住所1]")]
    [InlineData(PiiType.UsPassport, "[여권번호1]", "[US-PASSPORT1]", "[旅券番号1]")]
    [InlineData(PiiType.UsDriverStateId, "[운전면허번호1]", "[US-LICENSE1]", "[運転免許番号1]")]
    // Country identifiers keep their own abbreviation in every language.
    [InlineData(PiiType.UsSsn, "[SSN1]", "[SSN1]", "[SSN1]")]
    [InlineData(PiiType.JpMyNumber, "[MY-NUMBER1]", "[MY-NUMBER1]", "[MY-NUMBER1]")]
    [InlineData(PiiType.BrCpf, "[CPF1]", "[CPF1]", "[CPF1]")]
    public void EachLanguageWritesItsOwnLabel(PiiType type, string korean, string english, string japanese)
    {
        Assert.Equal(korean, TokenFor(type, ReplacementLanguage.ContractDefault));
        Assert.Equal(english, TokenFor(type, ReplacementLanguage.English));
        Assert.Equal(japanese, TokenFor(type, ReplacementLanguage.Japanese));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TwoTypesNeverShareALabel(ReplacementLanguage language)
    {
        var tokens = Enum.GetValues<PiiType>().Select(type => TokenFor(type, language)).ToList();

        Assert.Equal(tokens.Count, tokens.Distinct(StringComparer.Ordinal).Count());
        Assert.All(tokens, token => Assert.True(token.StartsWith('[') && token.EndsWith("1]", StringComparison.Ordinal), token));
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheDefaultMapStillWritesKorean_AndNumberingDoesNotDependOnTheLanguage(ReplacementLanguage language)
    {
        var map = new AliasMap(language);
        var first = map.GetOrAdd(new CanonicalValue(PiiType.Phone, "a"));
        var second = map.GetOrAdd(new CanonicalValue(PiiType.Phone, "b"));
        var again = map.GetOrAdd(new CanonicalValue(PiiType.Phone, "a"));

        Assert.Equal((1, 2, 1), (first.Number, second.Number, again.Number));
        Assert.Equal(first.Value, again.Value);
        Assert.Equal("[전화번호1]", new AliasMap().GetOrAdd(new CanonicalValue(PiiType.Phone, "a")).Value);
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheReplacerWritesTheTokensOfItsLanguage(ReplacementLanguage language)
    {
        const string text = "A:010-0000-0000!";
        var candidate = new DetectionCandidate(PiiType.Phone, new RawSpan(2, 13), RiskLevel.Level2, DetectionConfidence.High, new CanonicalValue(PiiType.Phone, "v"), "Test");
        var token = new AliasMap(language).GetOrAdd(candidate.Canonical!.Value);
        var assignment = new AliasAssignment(new CandidatePolicyDecision(new EvaluatedCandidate(candidate, TrustState.Untrusted), CandidateDisposition.Protect), token);

        Assert.Equal($"A:{token.Value}!", AliasReplacer.Apply(text, [assignment], language));
    }

    [Fact]
    public void TheReplacerRejectsATokenOfAnotherLanguage()
    {
        const string text = "A:010-0000-0000!";
        var candidate = new DetectionCandidate(PiiType.Phone, new RawSpan(2, 13), RiskLevel.Level2, DetectionConfidence.High, new CanonicalValue(PiiType.Phone, "v"), "Test");
        var token = new AliasMap(ReplacementLanguage.English).GetOrAdd(candidate.Canonical!.Value);
        var assignment = new AliasAssignment(new CandidatePolicyDecision(new EvaluatedCandidate(candidate, TrustState.Untrusted), CandidateDisposition.Protect), token);

        Assert.Throws<ArgumentException>(() => AliasReplacer.Apply(text, [assignment], ReplacementLanguage.Japanese));
    }

    [Fact]
    public void AnUndefinedLanguageIsRefused_NeverWrittenAsAnotherOne() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => TokenFor(PiiType.Phone, (ReplacementLanguage)99));

    [Theory]
    [MemberData(nameof(Languages))]
    public void TheCanonicalContractTokenIsTheSameInEveryLanguage(ReplacementLanguage language)
    {
        _ = TokenFor(PiiType.Name, language);

        Assert.Equal("[이름3]", new AliasIdentity(AliasFamilyTable.FamilyOf(PiiType.Name), 3).CanonicalContractToken);
    }
}

// PRIVON 0.4.9 -- the secret detector's "already protected" exception covers exactly the tokens PRIVON writes, and nothing that only looks like one.
public class OwnReplacementTokenTests
{
    private static int Secrets(string value) =>
        DetectionPipeline.CreateDefault().Detect($"secret = \"{value}\"").Candidates.Count(c => c.PiiType == PiiType.Secret);

    [Theory]
    [InlineData("[비밀정보1]")]
    [InlineData("[주민등록번호12]")]
    [InlineData("[SECRET1]")]
    [InlineData("[秘密情報3]")]
    [InlineData("[I-941]")]
    [InlineData("[SECRET999]")]
    [InlineData("[시크릿1]")]
    public void APrivonTokenIsNotASecret(string value) => Assert.Equal(0, Secrets(value));

    [Theory]
    [InlineData("[SECRET0]")]
    [InlineData("[SECRET01]")]
    [InlineData("[SECRETS1]")]
    [InlineData("[SECRET1]a9Kq2")]
    [InlineData("a9Kq2[SECRET1]")]
    [InlineData("[a9Kq2Zp1]")]
    [InlineData("a9Kq2Zp17x")]
    [InlineData("[SSN321549876]")]
    [InlineData("[PHONE821012345678]")]
    [InlineData("[PAN2024]")]
    [InlineData("[SECRET1000]")]
    public void AValueThatOnlyLooksLikeATokenIsStillASecret(string value) => Assert.Equal(1, Secrets(value));
}
