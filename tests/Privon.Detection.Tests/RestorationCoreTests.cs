using Privon.Core;
using Privon.Detection.Restoration;

namespace Privon.Detection.Tests;

/// <summary>0.5.0 -- docs/restoration.md §13. Every value here is synthetic.</summary>
public sealed class RestorationCoreTests
{
    private sealed class Clock
    {
        public DateTimeOffset Now = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    }

    private static SessionVault Vault(Clock? clock = null, params string[] letters)
    {
        clock ??= new Clock();
        var queue = new Queue<string>(letters.Length > 0 ? letters : ["KRTWMB", "PLQZXC", "DFGHJK", "NVSBCD"]);
        return new SessionVault(() => clock.Now, () => queue.Dequeue());
    }

    private static readonly DetectionPipeline Pipeline = DetectionPipeline.CreateDefault();

    // The whole app chain for one text: mask, detect, decide, protect everything that needs a decision, alias, replace.
    private static (string Text, IReadOnlyList<AliasAssignment> Assignments) Protect(SessionVault vault, string raw, ReplacementLanguage language = ReplacementLanguage.ContractDefault, bool remember = true)
    {
        var result = vault.Detect(raw, Pipeline.Detect);
        var decisions = CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate(result, [], []))
            .Select(d => d.Disposition == CandidateDisposition.NeedsDecision ? d with { Disposition = CandidateDisposition.Protect } : d)
            .ToList();
        decisions = [.. vault.AddUserValueDecisions(raw, decisions)];
        var assignments = AliasAssigner.Assign(decisions, vault.CreateAliasMap(language));
        var text = AliasReplacer.Apply(raw, assignments, language);
        if (remember) vault.RecordWrite(raw, text, assignments);
        return (text, assignments);
    }

    private const string Phone = "010-0000-1111";

    [Fact]
    public void PRE06_05_ATokenPastFiveDigitsIsStillOneOfTheSessions()
    {
        var vault = Vault();
        var map = vault.CreateAliasMap(ReplacementLanguage.ContractDefault);
        AliasToken last = default;
        for (int i = 0; i < 100_000; i++) last = map.GetOrAdd(new CanonicalValue(PiiType.Phone, $"p{i}"));

        Assert.Equal(100_000, last.Number);
        Assert.DoesNotContain("KRTWMB", vault.Mask($"앞 {last.Value} 뒤"));
    }

    [Fact]
    public void PRE06_05_AClockSetBackEndsTheSessionInsteadOfLengtheningIt()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        var (text, _) = Protect(vault, Phone);

        clock.Now -= TimeSpan.FromSeconds(30);   // a small correction is left alone
        Assert.False(vault.ExpireIfIdle());
        clock.Now -= TimeSpan.FromHours(5);

        Assert.True(vault.ExpireIfIdle());
        Assert.Equal(0, vault.Plan(text).RestoredCount);
    }

    [Fact]
    public void PRE06_05_TheSessionIsAsOldAsTheTimeThatReallyPassed_WhateverTheSystemClockIsSetTo()
    {
        var wall = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
        long counter = 0;
        var steady = new SteadyClock(() => wall, () => counter);
        var vault = new SessionVault(steady.Now, () => "KRTWMB");
        Protect(vault, Phone);

        wall -= TimeSpan.FromHours(2);   // set back after three hours ...
        counter += (long)TimeSpan.FromHours(3).TotalMilliseconds;
        Assert.False(vault.ExpireIfIdle());
        counter += (long)TimeSpan.FromHours(1).TotalMilliseconds;   // ... the fourth hour still ends it
        Assert.True(vault.ExpireIfIdle());

        var before = steady.Now();
        wall = before + TimeSpan.FromHours(8);   // the computer slept: the system clock is followed forward
        Assert.Equal(wall, steady.Now());
    }

    [Fact]
    public void M1_M2_TheSameValueKeepsItsToken_AcrossSeparateOperations()
    {
        var vault = Vault();
        Assert.Equal("연락 [전화번호1-KRTWMB]", Protect(vault, "연락 " + Phone).Text);
        Assert.Equal("다시 [전화번호1-KRTWMB]", Protect(vault, "다시 " + Phone).Text);
        Assert.Equal("[전화번호2-KRTWMB]", Protect(vault, "010-0000-2222").Text);
    }

    [Fact]
    public void M3_AfterClearing_NewLetters_AndNumbersStartAgain()
    {
        var vault = Vault();
        Protect(vault, "010-0000-2222");
        vault.Clear();
        Assert.Equal("[전화번호1-PLQZXC]", Protect(vault, Phone).Text);
        Assert.Equal(RestoreItemStatus.OtherSession, Assert.Single(vault.Plan("[전화번호1-KRTWMB]").Items).Status);
    }

    [Fact]
    public void M4_FourIdleHoursEndTheSession_UseKeepsItAlive()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        Protect(vault, Phone);
        clock.Now += TimeSpan.FromHours(3);
        Assert.Equal("[전화번호1-KRTWMB]", Protect(vault, Phone).Text);
        clock.Now += TimeSpan.FromHours(3);
        Assert.Equal("[전화번호1-KRTWMB]", Protect(vault, Phone).Text);
        clock.Now += TimeSpan.FromHours(4) + TimeSpan.FromMinutes(1);
        Assert.Equal("[전화번호1-PLQZXC]", Protect(vault, Phone).Text);
    }

    [Theory]
    [InlineData(ReplacementLanguage.ContractDefault)]
    [InlineData(ReplacementLanguage.English)]
    [InlineData(ReplacementLanguage.Japanese)]
    public void M5_ProtectingAProtectedTextAgainChangesNothing(ReplacementLanguage language)
    {
        var vault = Vault();
        var raw = "Full name: Jane Sample, 010-0000-1111, sample@example.com, 900101-1234567, api_key=abcd1234EFGH5678\n" +
                  "Address: 123 Sample Street, password: hunter2hunter2, Bearer abcdefgh12345678ZZ, 4111 1111 1111 1111";
        var once = Protect(vault, raw, language).Text;
        Assert.NotEqual(raw, once);
        Assert.Equal(once, Protect(vault, once, language).Text);
    }

    [Fact]
    public void M5_TheMaskCoversOnlyTokensThisSessionIssued()
    {
        var vault = Vault();
        var forged = "secret=\"[전화번호1-KRTWMB]abcdEFGH1234\"";   // nothing has been issued yet
        Assert.Equal(forged, vault.Mask(forged));
        Protect(vault, Phone);
        Assert.Equal(forged.Replace("[전화번호1-KRTWMB]", new string('\u00A4', "[전화번호1-KRTWMB]".Length)), vault.Mask(forged));
        Assert.Equal("[전화번호2-KRTWMB] [전화번호1-PLQZXC]", vault.Mask("[전화번호2-KRTWMB] [전화번호1-PLQZXC]"));
    }

    [Fact]
    public void M6_ChangingTheLanguageKeepsTheNumberAndTheLetters()
    {
        var vault = Vault();
        Protect(vault, Phone);
        Assert.Equal("[PHONE1-KRTWMB]", Protect(vault, Phone, ReplacementLanguage.English).Text);
        Assert.Equal("[電話番号1-KRTWMB]", Protect(vault, Phone, ReplacementLanguage.Japanese).Text);
        foreach (var token in new[] { "[전화번호1-KRTWMB]", "[PHONE1-KRTWMB]", "[電話番号1-KRTWMB]" })
            Assert.Equal(Phone, vault.Plan(token).ResultText);
    }

    [Fact]
    public void R1_Restore_PutsBackTheWrittenForm_AndFitsTheParticle()
    {
        var vault = Vault();
        var token = Protect(vault, Phone).Text;
        Assert.Equal($"{Phone}로 연락", vault.Plan($"{token}으로 연락").ResultText);
    }

    [Fact]
    public void R1_OnlyAConfirmedWriteCanBeRestored()
    {
        var vault = Vault();
        var token = Protect(vault, Phone, remember: false).Text;
        var plan = vault.Plan(token);
        Assert.Equal(token, plan.ResultText);
        Assert.Equal(RestoreItemStatus.Unknown, Assert.Single(plan.Items).Status);
    }

    [Theory]
    [InlineData("[전화번호1-PLQZXC]", RestoreItemStatus.OtherSession)]
    [InlineData("[전화번호9-KRTWMB]", RestoreItemStatus.Unknown)]
    [InlineData("[이메일1-KRTWMB]", RestoreItemStatus.Unknown)]
    [InlineData("[전화번호1]", RestoreItemStatus.Legacy)]
    [InlineData("[전화번호 1-KRTWMB]", RestoreItemStatus.Malformed)]
    [InlineData("전화번호1-KRTWMB", RestoreItemStatus.Malformed)]
    public void R2_AnythingElseIsLeftAsWrittenAndReported(string text, RestoreItemStatus status)
    {
        var vault = Vault();
        Protect(vault, Phone);
        var plan = vault.Plan("x " + text + " y");
        Assert.Equal("x " + text + " y", plan.ResultText);
        Assert.Equal(status, Assert.Single(plan.Items).Status);
        Assert.Equal(0, plan.RestoredCount);
    }

    [Theory]
    [InlineData("see https://example.com/{0} now", RestoreItemStatus.InLink)]
    [InlineData("see www.example.com?q={0} now", RestoreItemStatus.InLink)]
    [InlineData("[link](mailto:{0}) now", RestoreItemStatus.InLink)]
    [InlineData("run `call {0}` now", RestoreItemStatus.InCode)]
    [InlineData("```\nx = \"{0}\"\n```", RestoreItemStatus.InCode)]
    [InlineData("```py\nx = \"{0}\"", RestoreItemStatus.InCode)]
    public void R3_LinksAndCodeAreSkippedUnlessAsked(string template, RestoreItemStatus status)
    {
        var vault = Vault();
        var token = Protect(vault, Phone).Text;
        var text = string.Format(template, token);
        var plan = vault.Plan(text);
        Assert.Equal(text, plan.ResultText);
        Assert.Equal(status, Assert.Single(plan.Items).Status);
        Assert.Equal(string.Format(template, Phone), vault.Plan(text, new RestoreOptions(IncludeLinksAndCode: true)).ResultText);
    }

    [Fact]
    public void R4_Level3_IsFilledOnlyWhenAsked()
    {
        var vault = Vault();
        var protectedText = Protect(vault, "card 4111 1111 1111 1111").Text;
        var plan = vault.Plan(protectedText);
        Assert.Equal(protectedText, plan.ResultText);
        Assert.Equal(RestoreItemStatus.Level3Held, Assert.Single(plan.Items).Status);
        Assert.Equal("card 4111 1111 1111 1111", vault.Plan(protectedText, new RestoreOptions(IncludeLevel3: true)).ResultText);
    }

    [Theory]
    [InlineData("김철수", "이", "가")]
    [InlineData("김영", "가", "이")]
    [InlineData("김영", "는", "은")]
    [InlineData("김철수", "을", "를")]
    [InlineData("김영", "와", "과")]
    [InlineData("김일", "으로", "로")]
    [InlineData("김영", "로", "으로")]
    [InlineData("김영", "야", "아")]
    [InlineData("김철수", "이랑", "랑")]
    [InlineData("010-0000-1111", "으로", "로")]   // ends in 1 (일)
    [InlineData("010-0000-1110", "로", "으로")]   // ends in 0 (영)
    [InlineData("010-0000-1112", "은", "는")]
    [InlineData("김영", "로부터", "으로부터")]
    [InlineData("김철수", "이에요", "예요")]
    public void Josa_FitsTheRestoredValue(string value, string written, string expected) =>
        Assert.Equal(expected + " 연락", KoreanParticle.Fit(value, written + " 연락"));

    [Theory]
    [InlineData("sample@example.com", "으로 ")]   // ends in a Latin letter: left as written
    [InlineData("김영", "가게 ")]                  // the particle may be the start of a word
    [InlineData("김철수", "이번 ")]
    [InlineData("김철수", " 이")]
    [InlineData("김철수", "님이 ")]
    public void Josa_LeavesEverythingElseAsWritten(string value, string following) =>
        Assert.Equal(following, KoreanParticle.Fit(value, following));

    [Fact]
    public void P1_P2_AUserValueIsProtectedForTheSessionOnly()
    {
        var vault = Vault();
        Assert.True(vault.AddUserValue(UserValueKind.Name, "  홍길동  "));
        Assert.Equal("담당 [이름1-KRTWMB]님", Protect(vault, "담당 홍길동님").Text);
        Assert.Equal("[이름1-KRTWMB] 홍\u200B길", Protect(vault, "홍\u200B길동 홍\u200B길").Text);
        vault.Clear();
        Assert.Equal("담당 홍길동님", Protect(vault, "담당 홍길동님").Text);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("")]
    [InlineData("두 줄\n값")]
    public void P1_AUserValueOutsideTheLimitsIsRefused(string value) => Assert.False(Vault().AddUserValue(UserValueKind.Name, value));

    [Fact]
    public void P1_WhereADetectorAlreadyProtectsPartOfTheUserValue_TheRestIsStillCovered()
    {
        var vault = Vault();
        vault.AddUserValue(UserValueKind.Address, "한빛로 3 010-0000-1111 뒤편");
        var text = Protect(vault, "주소 한빛로 3 010-0000-1111 뒤편").Text;
        Assert.DoesNotContain("한빛로", text);
        Assert.DoesNotContain("0000", text);
        Assert.DoesNotContain("뒤편", text);
    }

    [Theory]
    [InlineData("AKIAABCDEFGHIJKLMNOP")]
    [InlineData("ASIAABCDEFGHIJKLMNOP")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("github_pat_11ABCDEFG0abcdefghijkl_mnopqrstuvwx")]
    [InlineData("sk-ant-api03-abcdefghijklmnopqrstuv")]
    [InlineData("sk-proj-abcdefghijklmnopqrstuv")]
    [InlineData("sk-abcdefghijklmnopqrstuvwxyz012345")]
    [InlineData("AIzaAbcdefghijklmnopqrstuvwxyz012345678")]
    [InlineData("xoxb-000000000-abcdefghij")]
    [InlineData("sk_live_abcdefghijklmnop1234")]
    [InlineData("glpat-abcdefghij0123456789")]
    [InlineData("eyJhbGciOiJub25lIn0.eyJzdWIiOiJzYW1wbGUifQ.c2lnbmF0dXJl")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----\nTUlJQ2tleWJvZHk=\n-----END RSA PRIVATE KEY-----")]
    public void K1_VendorKeyFormatsAreLevel3Secrets_WithoutAKeyName(string key)
    {
        var text = "값은 " + key + " 입니다";
        var candidate = Assert.Single(Pipeline.Detect(text).Candidates);
        Assert.Equal(PiiType.Secret, candidate.PiiType);
        Assert.Equal(RiskLevel.Level3, candidate.RiskLevel);
        Assert.Equal(key, text.Substring(candidate.Span.Start, candidate.Span.Length));
    }

    [Theory]
    [InlineData("AKIAABCDEFGHIJKL")]                      // too short
    [InlineData("xAKIAABCDEFGHIJKLMNOP")]                 // glued to a word
    [InlineData("AKIAABCDEFGHIJKLMNOPQ")]
    [InlineData("sk-short")]
    [InlineData("risk-abcdefghijklmnopqrstuvwxyz012345")]
    [InlineData("ghp_short")]
    public void K2_LookAlikesAreNotTaken(string value) => Assert.Empty(Pipeline.Detect("값 " + value + " 끝").Candidates);

    // A key-shaped string inside an e-mail address or a host name is part of that address: it must not take over and leave the rest of the address.
    [Theory]
    [InlineData("a@AKIAABCDEFGHIJKLMNOP.test")]
    [InlineData("a@sk-ant-api03-abcdefghijklmnopqrstuv.test")]
    [InlineData("AKIAABCDEFGHIJKLMNOP@example.com")]
    public void K2_AKeyShapeInsideAnAddressLeavesTheAddressWhole(string address)
    {
        var candidate = Assert.Single(Pipeline.Detect("메일 " + address).Candidates);
        Assert.Equal(PiiType.Email, candidate.PiiType);
        Assert.Equal(address.Length, candidate.Span.Length);
    }

    [Fact]
    public void K_AKeyWithItsNameIsOneCandidate()
    {
        var candidate = Assert.Single(Pipeline.Detect("api_key=AKIAABCDEFGHIJKLMNOP").Candidates);
        Assert.Equal(PiiType.Secret, candidate.PiiType);
    }

    [Fact]
    public void U_TheLastConfirmedProtectionIsKeptForUndo_AndDroppedWithTheSession()
    {
        var vault = Vault();
        var (protectedText, _) = Protect(vault, "원래 " + Phone);
        Assert.Equal("원래 [전화번호1-KRTWMB]", protectedText);
        Assert.True(vault.TryGetLastProtection(out var original, out var written));
        Assert.Equal(("원래 " + Phone, "원래 [전화번호1-KRTWMB]"), (original, written));
        vault.Clear();
        Assert.False(vault.TryGetLastProtection(out _, out _));
    }

    [Fact]
    public void Clear_RaisesEnded_SoCopiesAlreadyMadeCanBeTakenBack()
    {
        var vault = Vault();
        var ended = 0;
        vault.Ended += (_, _) => ended++;
        vault.Clear();
        Assert.Equal(1, ended);
    }

    [Fact]
    public void SessionLettersComeFromTheConsonantAlphabet_AndDiffer()
    {
        var seen = new HashSet<string>();
        for (int i = 0; i < 200; i++)
        {
            var letters = SessionLetters.Next();
            Assert.Matches("^[BCDFGHJKLMNPQRSTVWXZ]{6}$", letters);
            seen.Add(letters);
        }

        Assert.True(seen.Count > 190);
    }

    [Fact]
    public void EveryLabelInEveryLanguageNamesExactlyOneFamily()
    {
        var map = new Dictionary<string, string>();
        foreach (var type in Enum.GetValues<PiiType>())
        {
            var family = AliasFamilyTable.FamilyOf(type);
            foreach (var language in Enum.GetValues<ReplacementLanguage>())
            {
                var label = LocalizedAliasTokenRenderer.Instance.Render(new AliasIdentity(family, 1), language)[..^2];
                if (map.TryGetValue(label, out var other)) Assert.Equal(family.Value, other);
                map[label] = family.Value;
            }
        }
    }

    [Theory]
    [InlineData("secret=\"[전화번호1-PLQZXC]\"")]
    [InlineData("password: '[PHONE12-KRTWMB]'")]
    public void M5_ATokenOfAnotherSessionAsAQuotedValueIsNotASecret(string text) => Assert.Empty(Pipeline.Detect(text).Candidates);
}

/// <summary>0.5.0 -- the independent review's findings on the detection side (B2, B5, I1, I2, I3, key boundaries).</summary>
public sealed class RestorationReviewTests
{
    private static readonly DetectionPipeline Pipeline = DetectionPipeline.CreateDefault();

    private static SessionVault Vault() => new(() => DateTimeOffset.UnixEpoch, () => "KRTWMB");

    private static (string Text, IReadOnlyList<AliasAssignment> Assignments) Protect(SessionVault vault, string raw)
    {
        var decisions = CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate(vault.Detect(raw, Pipeline.Detect), [], []))
            .Select(d => d.Disposition == CandidateDisposition.NeedsDecision ? d with { Disposition = CandidateDisposition.Protect } : d)
            .ToList();
        var assignments = AliasAssigner.Assign(decisions, vault.CreateAliasMap(ReplacementLanguage.ContractDefault));
        var text = AliasReplacer.Apply(raw, assignments);
        vault.RecordWrite(raw, text, assignments);
        return (text, assignments);
    }

    [Fact]
    public void B2_ValuesThatDifferOnlyInTheTokenTheyHoldGetDifferentTokens()
    {
        var vault = Vault();
        Protect(vault, "010-0000-1111");
        Protect(vault, "010-0000-2222");
        var first = Protect(vault, "password: \"[전화번호1-KRTWMB]-Pass99\"").Text;
        var second = Protect(vault, "password: \"[전화번호2-KRTWMB]-Pass99\"").Text;
        Assert.NotEqual(first, second);
        Assert.Contains("[전화번호2-KRTWMB]-Pass99", vault.Plan(second, new RestoreOptions(IncludeLevel3: true)).ResultText);
    }

    [Fact]
    public void B5_AWriteConfirmedAfterTheSessionEndedLeavesNothingBehind()
    {
        var letters = new Queue<string>(["KRTWMB", "PLQZXC"]);
        var vault = new SessionVault(() => DateTimeOffset.UnixEpoch, () => letters.Dequeue());
        var decisions = CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate(Pipeline.Detect("010-0000-1111"), [], []));
        var assignments = AliasAssigner.Assign(decisions, vault.CreateAliasMap(ReplacementLanguage.ContractDefault));
        vault.Clear();                                     // the lock
        vault.RecordWrite("010-0000-1111", AliasReplacer.Apply("010-0000-1111", assignments), assignments);
        Assert.False(vault.TryGetLastProtection(out _, out _));
        Assert.Equal(0, vault.Plan("[전화번호1-KRTWMB]").RestoredCount);
    }

    [Theory]
    [InlineData("계좌번호: {0} 110-234-567890")]
    [InlineData("Name: {0} 123-45-6789")]
    public void I1_ASessionTokenTakesNoMoreRoomThanThePlainTokenDid(string context)
    {
        var vault = Vault();
        Protect(vault, "010-0000-1111");
        var with = vault.Detect(string.Format(context, "[전화번호1-KRTWMB]"), Pipeline.Detect).Candidates;
        var plain = Pipeline.Detect(string.Format(context, "[전화번호1]")).Candidates;
        Assert.Equal(plain.Select(c => (c.PiiType, c.RiskLevel, c.Span.Length)), with.Select(c => (c.PiiType, c.RiskLevel, c.Span.Length)));
    }

    [Theory]
    [InlineData("private_key: ")]
    [InlineData("token: ")]
    [InlineData("secret=")]
    [InlineData("")]
    public void I2_APrivateKeyBlockIsProtectedWhole_AfterAKeyNameToo(string prefix)
    {
        foreach (var kind in new[] { "PRIVATE KEY", "RSA PRIVATE KEY", "PGP PRIVATE KEY BLOCK" })
        {
            var block = $"-----BEGIN {kind}-----\nTUlJQ2tleWJvZHk=\n-----END {kind}-----";
            var candidate = Assert.Single(Pipeline.Detect(prefix + block).Candidates);
            Assert.Equal((prefix.Length, block.Length), (candidate.Span.Start, candidate.Span.Length));
        }
    }

    [Theory]
    [InlineData("https://e.test/?q='{0}'")]
    [InlineData("https://e.test/?q=\"{0}\"")]
    [InlineData("[a](/p?q={0} \"title\")")]
    [InlineData("[a](<//e.test/a b?q={0}>)")]
    [InlineData("<a href=\"//e.test/{0}\">x</a>")]
    [InlineData("mailto:{0}")]
    [InlineData("`` {0} ``")]
    [InlineData("~~~\n{0}\n~~~")]
    public void I3_MoreFormsOfLinkAndCodeAreNotFilledByDefault(string template)
    {
        var vault = Vault();
        var token = Protect(vault, "010-0000-1111").Text;
        var text = string.Format(template, token);
        Assert.Equal(text, vault.Plan(text).ResultText);
        Assert.Equal(1, vault.Plan(text, new RestoreOptions(IncludeLinksAndCode: true)).RestoredCount);
    }

    [Theory]
    [InlineData("AKIAABCDEFGHIJKLMNOP.Next")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789.git")]
    [InlineData("https://ghp_abcdefghijklmnopqrstuvwxyz0123456789@github.test/x")]
    [InlineData("sk-svcacct-abcdefghijklmnopqrstuv")]
    public void KeysNextToOrdinaryPunctuationAndInUrlCredentialsAreFound(string text) =>
        Assert.Contains(Pipeline.Detect(text).Candidates, c => c.PiiType == PiiType.Secret && c.RiskLevel == RiskLevel.Level3);
}

/// <summary>0.5.0 -- the re-verification's findings (N1, N2): a wider match never costs coverage, and only a real e-mail address keeps a key-shaped part.</summary>
public sealed class RestorationRecheckTests
{
    private static readonly DetectionPipeline Pipeline = DetectionPipeline.CreateDefault();

    private static string Uncovered(string text)
    {
        var covered = new bool[text.Length];
        foreach (var c in Pipeline.Detect(text).Candidates) covered.AsSpan(c.Span.Start, c.Span.Length).Fill(true);
        return new string(text.Where((_, i) => !covered[i]).ToArray());
    }

    [Theory]
    [InlineData("secret: \"see -----BEGIN PRIVATE KEY----- header\"\npassword: hunter2xyz")]
    [InlineData("password=admin1xx-----BEGIN PRIVATE KEY-----\nTUlJQ2tl\nsecret=hunter2xyz")]
    [InlineData("token=abcdefghij12-----BEGIN PRIVATE KEY-----\npassword: hunter2xyz\n-----END PRIVATE KEY-----")]
    [InlineData("secret: \"x -----BEGIN PRIVATE KEY-----\nTUlJQ2tleWJvZHk=\nmore\"\npassword: hunter2xyz")]
    public void N1_AKeyBlockNeverCostsAnotherSecretItsProtection(string text)
    {
        var rest = Uncovered(text);
        Assert.DoesNotContain("hunter2xyz", rest);
        Assert.DoesNotContain("TUlJQ2tl", rest);
    }

    [Fact]
    public void N1_AnUnterminatedKeyBlockTakesItsKeyLines_NotTheWholeRest()
    {
        var text = "-----BEGIN PRIVATE KEY-----\nTUlJQ2tleWJvZHk=\nQUJDREVGR0g=\n\nThanks, see you on Friday.";
        var candidate = Assert.Single(Pipeline.Detect(text).Candidates);
        Assert.Equal("-----BEGIN PRIVATE KEY-----\nTUlJQ2tleWJvZHk=\nQUJDREVGR0g=", text.Substring(candidate.Span.Start, candidate.Span.Length));
    }

    // A line after a cut-off key is taken only when the whole line is key characters: an ordinary line must not be cut in two.
    [Theory]
    [InlineData("-----BEGIN PRIVATE KEY-----\n010-0000-1111", "0000")]
    [InlineData("-----BEGIN PRIVATE KEY-----\na@b.test", "b.test")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nTUlJQ2tleWJvZHk=\nsomeone@example.com", "example.com")]
    [InlineData("-----BEGIN PRIVATE KEY-----\nTUlJQ2tleWJvZHk=\n010-0000-1111 연락", "1111")]
    public void N3_AnOrdinaryLineAfterACutOffKeyKeepsItsOwnProtection(string text, string fragment) =>
        Assert.DoesNotContain(fragment, Uncovered(text));

    [Theory]
    [InlineData("{\"email\":\"a@b.test\",\"key\":\"sk-ant-api03-abcdefghijklmnopqrstuv\"}")]
    [InlineData("{\"key\":\"sk-ant-api03-abcdefghijklmnopqrstuv\",\"email\":\"a@b.test\"}")]
    [InlineData("a@b.test,sk-ant-api03-abcdefghijklmnopqrstuv")]
    [InlineData("sk-ant-api03-abcdefghijklmnopqrstuv,a@b.test")]
    [InlineData("{\"url\":\"https://e.test\",\"key\":\"sk-ant-api03-abcdefghijklmnopqrstuv\",\"email\":\"a@b.test\"}")]
    public void N2_AnAddressElsewhereOnTheLineDoesNotHideAKey(string text) => Assert.DoesNotContain("sk-ant-api03", Uncovered(text));
}
