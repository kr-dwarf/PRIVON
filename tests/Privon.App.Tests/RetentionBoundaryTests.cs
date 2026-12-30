using System.Collections;
using System.Reflection;
using Privon.App;
using Privon.Detection.Restoration;
using Privon.Windows;

namespace Privon.App.Tests;

// 0.6.0 (docs/lifetime.md §3) -- what outlives the look at a copy while its decision waits. Synthetic values only.
public sealed class RetentionBoundaryTests
{
    [Fact]
    public void APendingDecisionHoldsItsCandidateValuesOnly_NotTheCopiedText_AndTheNextCopyOrALockDropsIt()
    {
        var text = new string('가', 200_000) + " 37.5665,126.9780";
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);
        var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider());
        var target = new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");
        var plan = processor.Process(target, new ClipboardTextSnapshot(1, true, text)).DecisionPlan;
        Assert.NotNull(plan);

        Assert.True(publisher.TryPublish(lifecycle.CurrentGeneration, text, plan));
        var held = StringsReachableFrom(lifecycle.GetActiveScope()!);

        Assert.NotEmpty(held);   // the walk does reach the values the decision is about
        Assert.All(held, value => Assert.True(value.Length < 100, $"a {value.Length}-character string is kept"));

        lifecycle.AdvanceOnClipboardNotification();
        Assert.Null(lifecycle.GetActiveScope());

        Assert.True(publisher.TryPublish(lifecycle.CurrentGeneration, text, plan));
        lifecycle.Reset();
        Assert.Null(lifecycle.GetActiveScope());
    }

    private static List<string> StringsReachableFrom(object root)
    {
        var found = new List<string>();
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<object>([root]);
        while (queue.TryDequeue(out var next))
        {
            if (next is string value) { found.Add(value); continue; }
            var type = next.GetType();
            if (type.IsPrimitive || type.IsEnum || next is Delegate || next is Type || !seen.Add(next)) continue;
            if (next is IEnumerable items)
                foreach (var item in items) if (item is not null) queue.Enqueue(item);
            for (var current = type; current is not null; current = current.BaseType)
                foreach (var field in current.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (field.GetValue(next) is { } held) queue.Enqueue(held);
        }

        return found;
    }

    // Controller decision (F-3): over the bounds no value is kept; what waits is only the question whether to protect the whole copy.
    [Theory]
    [InlineData(SessionVault.MaxStoredValues + 1, 8)]
    [InlineData(1, SessionVault.MaxStoredValueLength + 1)]
    [InlineData(300, 4_000)]   // within both, over the total
    public void ADecisionOverTheBoundsKeepsNoValue_OnlyTheQuestion(int count, int length)
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);

        Assert.True(publisher.TryPublish(lifecycle.CurrentGeneration, "synthetic", Plan(count, length)));

        var scope = lifecycle.GetActiveScope()!;
        Assert.True(scope.WholeCopy);
        Assert.Empty(scope.Items);
        Assert.All(StringsReachableFrom(scope), value => Assert.True(value.Length < 100, $"a {value.Length}-character string is kept"));
    }

    [Fact]
    public void ADecisionWithinTheBoundsIsAsBefore()
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        Assert.True(new ClipboardDecisionSessionPublisher(lifecycle).TryPublish(lifecycle.CurrentGeneration, "synthetic", Plan(2, 8)));
        Assert.False(lifecycle.GetActiveScope()!.WholeCopy);
        Assert.Equal(2, lifecycle.GetActiveScope()!.Items.Count);
    }

    private const string Mixed = "37.5665,126.9780 연락처 010-0000-1111";

    private sealed class Asked
    {
        public readonly ClipboardDecisionScopeLifecycle Lifecycle = new();
        public readonly FakeClipboardReadTransport Read = new();
        public readonly FakeClipboardWriteTransport Write = new() { NextResult = ClipboardWriteResult.Success(8) };
        public readonly SessionVault Vault = new(() => new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), () => "KRTWMB");
        public readonly ClipboardDecisionActionResolver Resolver;
        public readonly ClipboardDecisionScope Scope;

        public Asked(IProtectionCategorySettingsProvider? categories = null, string text = Mixed)
        {
            var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(),
                categories ?? new FakeProtectionCategorySettingsProvider(), vault: Vault);
            Resolver = new ClipboardDecisionActionResolver(new ClipboardOperationGate(), Lifecycle, new FakeForegroundTargetCapture(), Read, Write, processor,
                new FakeClipboardComposerVerificationHandoff());
            Assert.True(new ClipboardDecisionSessionPublisher(Lifecycle).TryPublish(Lifecycle.CurrentGeneration, text, Plan(SessionVault.MaxStoredValues + 1, 8)));
            Scope = Lifecycle.GetActiveScope()!;
            OnClipboard(text);
        }

        public void OnClipboard(string text, uint sequence = 7) =>
            Read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(sequence, true, text));

        public Task<ClipboardDecisionActionResult> Approve() => ((IClipboardDecisionResolver)Resolver).ProtectWholeCopyAsync(Scope, null);
    }

    [Fact]
    public async Task ApprovingProtectsTheSameCopy_EverythingInIt_AndItCanBeUndone()
    {
        var asked = new Asked();

        var result = await asked.Approve();

        Assert.Equal((ClipboardDecisionActionOutcome.Applied, true), (result.Outcome, result.ScopeCommitted));
        var written = Assert.Single(asked.Write.ReceivedReplacementTexts);
        Assert.DoesNotContain("010-0000-1111", written);
        Assert.DoesNotContain("37.5665", written);
        Assert.Equal(7u, Assert.Single(asked.Write.ReceivedSequences));
        Assert.True(asked.Vault.TryGetLastProtection(out var original, out _));
        Assert.Equal(Mixed, original);
        Assert.True(asked.Scope.Committed);
    }

    [Fact]
    public async Task ApprovingLeavesACategoryTheUserSwitchedOffAsItIs()
    {
        var asked = new Asked(new FakeProtectionCategorySettingsProvider(Privon.Storage.ProtectionCategorySettings.AllOn with { PhoneEnabled = false }));

        await asked.Approve();

        var written = Assert.Single(asked.Write.ReceivedReplacementTexts);
        Assert.Contains("010-0000-1111", written);
        Assert.DoesNotContain("37.5665", written);
    }

    [Fact]
    public async Task ApprovingWritesNothingOverAnotherContent()
    {
        var asked = new Asked();
        asked.OnClipboard("다른 복사 010-0000-2222", sequence: 9);

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, (await asked.Approve()).Outcome);
        Assert.Empty(asked.Write.ReceivedReplacementTexts);
    }

    [Fact]
    public async Task ApprovingAfterANewerCopyOrAnEndedSessionWritesNothing()
    {
        var asked = new Asked();
        asked.Lifecycle.AdvanceOnClipboardNotification();

        Assert.Equal(ClipboardDecisionActionOutcome.Stale, (await asked.Approve()).Outcome);
        Assert.Empty(asked.Write.ReceivedReplacementTexts);
        Assert.Equal(0, asked.Read.ReadCallCount);
    }

    // The real case: more coordinates than are kept, and a phone number that would have been protected without asking.
    [Fact]
    public async Task AnOverTheBoundCopyFromTheRealDetectorsIsProtectedWholeOnApproval()
    {
        var text = string.Join('\n', Enumerable.Range(0, SessionVault.MaxStoredValues + 1).Select(i => $"37.{5000 + i},126.9780")) + "\n연락처 010-0000-1111";
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(),
            vault: new SessionVault(() => new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), () => "KRTWMB"));
        var outcome = processor.ProcessWithAutoProtect(new FakeForegroundTargetCapture().SnapshotToReturn, new ClipboardTextSnapshot(7, true, text));
        Assert.Null(outcome.WritePlan);
        Assert.True(outcome.DecisionPlan!.Items.Count > SessionVault.MaxStoredValues);
        Assert.True(new ClipboardDecisionSessionPublisher(lifecycle).TryPublish(lifecycle.CurrentGeneration, text, outcome.DecisionPlan));
        var read = new FakeClipboardReadTransport { NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(7, true, text)) };
        var write = new FakeClipboardWriteTransport { NextResult = ClipboardWriteResult.Success(8) };
        IClipboardDecisionResolver resolver = new ClipboardDecisionActionResolver(new ClipboardOperationGate(), lifecycle, new FakeForegroundTargetCapture(), read,
            write, processor, new FakeClipboardComposerVerificationHandoff());

        var result = await resolver.ProtectWholeCopyAsync(lifecycle.GetActiveScope()!, null);

        Assert.Equal(ClipboardDecisionActionOutcome.Applied, result.Outcome);
        var written = Assert.Single(write.ReceivedReplacementTexts);
        Assert.DoesNotContain("010-0000-1111", written);
        Assert.DoesNotContain(",126.9780", written);
    }

    [Fact]
    public void ThePromptAsksOnce_AndAnApprovalGoesToTheWholeCopy()
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);
        var resolver = new FakeClipboardDecisionResolver();
        var surfaces = new List<FakeDecisionPromptSurface>();
        using var prompts = new DecisionPromptCoordinator(publisher, lifecycle, resolver, new FakeDispatcherScheduler { RunSynchronously = true }, () =>
        {
            var surface = new FakeDecisionPromptSurface();
            surfaces.Add(surface);
            return surface;
        });
        prompts.Start();
        resolver.Enqueue(ClipboardDecisionActionResult.Applied(clipboardMutated: true, scopeCommitted: true));
        publisher.TryPublish(lifecycle.CurrentGeneration, "synthetic", Plan(SessionVault.MaxStoredValues + 1, 8));

        var prompt = Assert.Single(surfaces);
        Assert.Equal(1, prompt.WholeCopyQuestionCount);   // it says what is being asked, and what cannot be taken back
        prompt.RaiseProtectAllRequested();

        Assert.Single(resolver.WholeCalls);
        Assert.Empty(resolver.Calls);
        Assert.True(prompt.IsClosed);
    }

    [Fact]
    public async Task ACopyOverTheBoundsIsShownAsAwaitingAChoice()
    {
        var read = new FakeClipboardReadTransport { NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(7, true, "synthetic")) };
        var processor = new FakeClipboardPrivacyProcessor { DecisionPlanToReturn = Plan(SessionVault.MaxStoredValues + 1, 8) };
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var recorder = new FakeClipboardDiagnosticRecorder();
        var status = new ClipboardProtectionStatusTracker(recorder);
        using var coordinator = new ClipboardPrivacyCoordinator(read, new FakeForegroundTargetCapture(), processor, new FakeClipboardWriteTransport(), lifecycle,
            new ClipboardDecisionSessionPublisher(lifecycle), new ClipboardOperationGate(), new FakeClipboardComposerVerificationHandoff(),
            new FakeClipboardComposerVerificationInvalidation(), diagnostics: status);
        coordinator.Start();

        read.RaiseChanged(new ClipboardChangeNotification(7, true, true, false));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!recorder.Events.Any(e => e.Stage == ClipboardDiagnosticStage.AttemptTerminal) && DateTime.UtcNow < deadline) await Task.Delay(10);
        coordinator.Stop();

        Assert.True(lifecycle.GetActiveScope()!.WholeCopy);
        Assert.Equal(Privon.Core.ProtectionState.NeedsDecision, status.Current.State);
    }

    // Controller decision: nothing waits for a decision past the end of the session -- "forget now" or the limits.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APendingDecisionIsDroppedWhenTheSessionEnds(bool byTheLimit)
    {
        var now = new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero);
        var vault = new SessionVault(() => now, () => "KRTWMB");
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        PrivonAppComposition.DropPendingDecisionWhenSessionEnds(vault, lifecycle);
        var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: vault);
        var target = new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");
        var plan = processor.Process(target, new ClipboardTextSnapshot(1, true, "37.5665,126.9780")).DecisionPlan!;
        Assert.True(new ClipboardDecisionSessionPublisher(lifecycle).TryPublish(lifecycle.CurrentGeneration, "37.5665,126.9780", plan));

        if (byTheLimit)
        {
            now += SessionVault.DefaultAbsoluteLimit + TimeSpan.FromMinutes(1);
            vault.ExpireIfIdle();
        }
        else
        {
            vault.Clear();
        }

        Assert.False(lifecycle.HasActiveScope);
    }

    // Recheck G-1: the late refusal of an older copy must not touch a newer one that has arrived meanwhile.
    [Fact]
    public void TheRefusalOfAnOlderCopysDecisionLeavesANewerCopyToBeLookedAt()
    {
        var vault = new SessionVault(() => new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), () => "KRTWMB");
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle, () => vault.Ends);
        var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: vault);
        var target = new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");
        var plan = processor.Process(target, new ClipboardTextSnapshot(1, true, "37.5665,126.9780")).DecisionPlan!;
        long generation = lifecycle.CurrentGeneration;

        vault.Clear();
        long newer = lifecycle.AdvanceOnClipboardNotification();

        Assert.False(publisher.TryPublish(generation, "37.5665,126.9780", plan));
        Assert.Equal(newer, lifecycle.CurrentGeneration);
        Assert.True(lifecycle.TryBeginEvaluation(newer));
    }

    private static ClipboardDecisionPlan Plan(int count, int length) => new(Enumerable.Range(0, count)
        .Select(i => new ClipboardDecisionItem(
            new Privon.Detection.CanonicalValue(Privon.Detection.PiiType.GpsCoordinate, i.ToString().PadLeft(length, '1')), Privon.Core.RiskLevel.Level1))
        .ToList());

    // Final review F-2: forgotten while the copy was being looked at -- its decision is not kept, and the copy can be looked at again.
    [Fact]
    public void ADecisionEvaluatedBeforeTheSessionEndedIsNotKept()
    {
        var vault = new SessionVault(() => new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), () => "KRTWMB");
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle, () => vault.Ends);
        var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: vault);
        var target = new ForegroundTargetSnapshot(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");
        var plan = processor.Process(target, new ClipboardTextSnapshot(1, true, "37.5665,126.9780")).DecisionPlan!;
        long generation = lifecycle.CurrentGeneration;

        vault.Clear();

        Assert.False(publisher.TryPublish(generation, "37.5665,126.9780", plan));
        Assert.False(lifecycle.HasActiveScope);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, lifecycle.EvaluationState);

        var again = processor.Process(target, new ClipboardTextSnapshot(1, true, "37.5665,126.9780")).DecisionPlan!;
        Assert.True(publisher.TryPublish(lifecycle.CurrentGeneration, "37.5665,126.9780", again));
    }
}
