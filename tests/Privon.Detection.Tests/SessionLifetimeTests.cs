using Privon.Core;
using Privon.Detection.Restoration;

namespace Privon.Detection.Tests;

/// <summary>0.6.0 -- docs/lifetime.md §2, §3. Every value here is synthetic.</summary>
public sealed class SessionLifetimeTests
{
    private sealed class Clock
    {
        public DateTimeOffset Now = new(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
    }

    private static SessionVault Vault(Clock clock, Func<TimeSpan>? limit = null)
    {
        var letters = new Queue<string>(["KRTWMB", "PLQZXC", "DFGHJK", "NVSBCD"]);
        return new SessionVault(() => clock.Now, () => letters.Dequeue(), limit);
    }

    // Protects the given values (one candidate each) and records the write, as the app does once it is confirmed on the clipboard.
    private static (string Written, IReadOnlyList<AliasAssignment> Assignments) Protect(SessionVault vault, params string[] values)
    {
        var raw = string.Join(' ', values);
        var decisions = new List<CandidatePolicyDecision>();
        int at = 0;
        foreach (var value in values)
        {
            var candidate = new DetectionCandidate(PiiType.Phone, new RawSpan(at, value.Length), RiskLevel.Level2, DetectionConfidence.High,
                new CanonicalValue(PiiType.Phone, value), "Synthetic", DetectorId: DetectorId.Create("test.value"), Evidence: ResolutionEvidence.NotModelled, ResolutionRank: 0);
            decisions.Add(new CandidatePolicyDecision(new EvaluatedCandidate(candidate, TrustState.Untrusted), CandidateDisposition.Protect));
            at += value.Length + 1;
        }

        var assignments = AliasAssigner.Assign(decisions, vault.CreateAliasMap(ReplacementLanguage.ContractDefault));
        var written = AliasReplacer.Apply(raw, assignments, ReplacementLanguage.ContractDefault);
        vault.RecordWrite(raw, written, assignments);
        return (written, assignments);
    }

    // Keeps the session in use: once an hour, without ever being idle.
    private static void UseFor(SessionVault vault, Clock clock, string text, TimeSpan duration)
    {
        for (var passed = TimeSpan.Zero; passed < duration; passed += TimeSpan.FromHours(1))
        {
            clock.Now += TimeSpan.FromHours(1);
            vault.Plan(text);
        }
    }

    [Theory]
    [InlineData(8)]
    [InlineData(12)]
    [InlineData(24)]
    public void T_M1_ASessionInUseStillEndsAtItsAbsoluteLimit(int hours)
    {
        var clock = new Clock();
        var vault = Vault(clock, () => TimeSpan.FromHours(hours));
        int ended = 0;
        vault.Ended += (_, _) => ended++;
        var (written, _) = Protect(vault, "010-0000-1111");

        UseFor(vault, clock, written, TimeSpan.FromHours(hours - 1));
        clock.Now += TimeSpan.FromHours(1) - TimeSpan.FromSeconds(1);
        Assert.Equal(1, vault.Plan(written).RestoredCount);
        Assert.Equal(0, ended);

        clock.Now += TimeSpan.FromSeconds(1);
        var plan = vault.Plan(written);

        Assert.Equal(0, plan.RestoredCount);
        Assert.Equal(RestoreItemStatus.OtherSession, plan.Items.Single().Status);
        Assert.Equal(1, ended);
    }

    [Fact]
    public void T_M1_TheDefaultAbsoluteLimitIsTwelveHours()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        var (written, _) = Protect(vault, "010-0000-1111");

        UseFor(vault, clock, written, TimeSpan.FromHours(11));
        Assert.False(vault.ExpireIfIdle());
        clock.Now += TimeSpan.FromHours(1);
        Assert.True(vault.ExpireIfIdle());
    }

    [Fact]
    public void T_M1_TheLimitIsMeasuredFromTheFirstThingRemembered_NotFromStartup()
    {
        var clock = new Clock();
        var vault = Vault(clock, () => TimeSpan.FromHours(8));
        clock.Now += TimeSpan.FromHours(30);
        var (written, _) = Protect(vault, "010-0000-1111");

        clock.Now += TimeSpan.FromHours(3);
        Assert.Equal(1, vault.Plan(written).RestoredCount);
    }

    [Fact]
    public void T_M1_AUserValueAloneStartsTheLimitToo()
    {
        var clock = new Clock();
        var vault = Vault(clock, () => TimeSpan.FromHours(8));
        Assert.True(vault.AddUserValue(UserValueKind.Name, "합성이름"));
        for (int hour = 0; hour < 8; hour++)
        {
            clock.Now += TimeSpan.FromHours(1);
            vault.Plan("x");
            if (hour < 7) Assert.Equal(1, vault.UserValueCount);
        }

        Assert.Equal(0, vault.UserValueCount);
    }

    [Fact]
    public void T_M3_TheOriginalForUndoIsDroppedAfterTenMinutes_AndTheTokensStay()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        var (written, _) = Protect(vault, "010-0000-1111");

        clock.Now += TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1);
        Assert.True(vault.TryGetLastProtection(out var original, out _));
        Assert.Equal("010-0000-1111", original);

        clock.Now += TimeSpan.FromSeconds(1);
        Assert.False(vault.TryGetLastProtection(out original, out var last));
        Assert.Equal((string.Empty, string.Empty), (original, last));
        Assert.Equal(1, vault.Plan(written).RestoredCount);
    }

    [Fact]
    public void T_M3_AnOriginalTooLongToKeepLeavesNoUndo_NotTheOneBefore()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        Protect(vault, "010-0000-1111");

        var raw = new string('a', SessionVault.MaxUndoLength) + " 010-0000-2222";
        var candidate = new DetectionCandidate(PiiType.Phone, new RawSpan(SessionVault.MaxUndoLength + 1, 13), RiskLevel.Level2, DetectionConfidence.High,
            new CanonicalValue(PiiType.Phone, "010-0000-2222"), "Synthetic", DetectorId: DetectorId.Create("test.value"), Evidence: ResolutionEvidence.NotModelled, ResolutionRank: 0);
        var assignments = AliasAssigner.Assign([new CandidatePolicyDecision(new EvaluatedCandidate(candidate, TrustState.Untrusted), CandidateDisposition.Protect)],
            vault.CreateAliasMap(ReplacementLanguage.ContractDefault));
        var written = AliasReplacer.Apply(raw, assignments, ReplacementLanguage.ContractDefault);
        vault.RecordWrite(raw, written, assignments);

        Assert.False(vault.TryGetLastProtection(out _, out _));
        Assert.Equal(1, vault.Plan(written[SessionVault.MaxUndoLength..]).RestoredCount);
    }

    [Fact]
    public void T_M4_PastTheNumberOfValuesKept_ProtectionGoesOnAndTheRestIsSaidNotToBeKept()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        var values = Enumerable.Range(0, SessionVault.MaxStoredValues + 2).Select(i => $"v{i:D6}").ToArray();

        var (written, assignments) = Protect(vault, values);
        var plan = vault.Plan(written);

        Assert.All(assignments, assignment => Assert.NotNull(assignment.Alias));
        Assert.Equal(SessionVault.MaxStoredValues, plan.RestoredCount);
        Assert.Equal(2, plan.Items.Count(item => item.Status == RestoreItemStatus.NotKept));
        Assert.Equal(2, vault.Describe().NotKept);
        Assert.Equal(SessionVault.MaxStoredValues, vault.Describe().Values);
    }

    [Fact]
    public void T_M4_AValueLongerThanTheLimitIsNotKept()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        var (written, _) = Protect(vault, new string('7', SessionVault.MaxStoredValueLength + 1), "010-0000-1111");

        var plan = vault.Plan(written);

        Assert.Equal(1, plan.RestoredCount);
        Assert.Equal([RestoreItemStatus.NotKept, RestoreItemStatus.Restored], plan.Items.Select(item => item.Status));
    }

    [Fact]
    public void T_M4_TheTotalOfTheValuesKeptHasALimit()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        int fit = SessionVault.MaxStoredCharacters / SessionVault.MaxStoredValueLength;
        var values = Enumerable.Range(0, fit + 1).Select(i => i.ToString("D4") + new string('x', SessionVault.MaxStoredValueLength - 4)).ToArray();

        var (written, _) = Protect(vault, values);

        Assert.Equal(fit, vault.Plan(written).RestoredCount);
    }

    [Fact]
    public void T_M4_AValueTheSessionNoLongerRemembersGetsOneNumberWithinOneOperation()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        Protect(vault, Enumerable.Range(0, SessionVault.MaxStoredValues).Select(i => $"v{i:D6}").ToArray());

        var map = vault.CreateAliasMap(ReplacementLanguage.ContractDefault);
        var first = map.GetOrAdd(new CanonicalValue(PiiType.Phone, "beyond"));
        var again = map.GetOrAdd(new CanonicalValue(PiiType.Phone, "beyond"));
        var other = map.GetOrAdd(new CanonicalValue(PiiType.Phone, "beyond-2"));

        Assert.Equal(first.Value, again.Value);
        Assert.NotEqual(first.Number, other.Number);
        Assert.True(first.Number > SessionVault.MaxStoredValues);
    }

    // Review: the numbering remembers canonical values, so it has the same limits on one value and on their total as the map.
    [Fact]
    public void T_M4_TheNumberingDoesNotKeepAValueOverTheLengthLimit()
    {
        var vault = Vault(new Clock());
        var value = new CanonicalValue(PiiType.Phone, new string('7', SessionVault.MaxStoredValueLength + 1));

        var first = vault.CreateAliasMap(ReplacementLanguage.ContractDefault).GetOrAdd(value);
        var later = vault.CreateAliasMap(ReplacementLanguage.ContractDefault).GetOrAdd(value);

        Assert.NotEqual(first.Number, later.Number);   // not kept, so a later operation cannot know it was seen
    }

    [Fact]
    public void T_M4_TheNumberingHasALimitOnTheTotalItKeeps()
    {
        var vault = Vault(new Clock());
        int fit = SessionVault.MaxStoredCharacters / SessionVault.MaxStoredValueLength;
        var map = vault.CreateAliasMap(ReplacementLanguage.ContractDefault);
        for (int i = 0; i < fit; i++) map.GetOrAdd(new CanonicalValue(PiiType.Phone, i.ToString("D4") + new string('x', SessionVault.MaxStoredValueLength - 4)));
        var beyond = new CanonicalValue(PiiType.Phone, new string('y', SessionVault.MaxStoredValueLength));

        var first = vault.CreateAliasMap(ReplacementLanguage.ContractDefault).GetOrAdd(beyond);
        var later = vault.CreateAliasMap(ReplacementLanguage.ContractDefault).GetOrAdd(beyond);

        Assert.NotEqual(first.Number, later.Number);
    }

    [Fact]
    public void T_M4_UserValuesHaveALimit()
    {
        var vault = Vault(new Clock());
        for (int i = 0; i < SessionVault.MaxUserValues; i++) Assert.True(vault.AddUserValue(UserValueKind.Name, $"이름{i:D4}"));

        Assert.False(vault.AddUserValue(UserValueKind.Name, "하나더"));
        Assert.True(vault.AddUserValue(UserValueKind.Name, "이름0000"));   // already there
    }

    [Fact]
    public void T_M1_TheDescriptionGivesCountsAndTimes_AndNoValue()
    {
        var clock = new Clock();
        var vault = Vault(clock, () => TimeSpan.FromHours(8));
        var empty = vault.Describe();
        Assert.Equal((0, 0, 0), (empty.Values, empty.NotKept, empty.UserValues));
        Assert.Null(empty.EndsIn);
        Assert.Null(empty.UndoEndsIn);

        Protect(vault, "010-0000-1111");
        clock.Now += TimeSpan.FromMinutes(3);
        var summary = vault.Describe();

        Assert.Equal(1, summary.Values);
        Assert.Equal(SessionVault.IdleLimit - TimeSpan.FromMinutes(3), summary.EndsIn);   // the idle limit comes first here
        Assert.Equal(TimeSpan.FromMinutes(7), summary.UndoEndsIn);
        Assert.DoesNotContain("010-0000-1111", summary.ToString());
    }

    [Fact]
    public void T_M1_LookingAtTheDescriptionIsNotUse()
    {
        var clock = new Clock();
        var vault = Vault(clock);
        var (written, _) = Protect(vault, "010-0000-1111");

        for (int hour = 0; hour < 4; hour++)
        {
            clock.Now += TimeSpan.FromHours(1);
            vault.Describe();
        }

        Assert.Equal(0, vault.Plan(written).RestoredCount);
    }
}
