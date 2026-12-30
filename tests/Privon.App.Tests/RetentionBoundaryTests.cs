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

    // Controller decision: what waits for a decision is bounded, as the session map is.
    [Theory]
    [InlineData(SessionVault.MaxStoredValues + 1, 8)]
    [InlineData(1, SessionVault.MaxStoredValueLength + 1)]
    [InlineData(300, 4_000)]   // within both, over the total
    public void ADecisionOverTheBoundsIsNotKept(int count, int length)
    {
        var lifecycle = new ClipboardDecisionScopeLifecycle();
        var publisher = new ClipboardDecisionSessionPublisher(lifecycle);

        Assert.False(publisher.TryPublish(lifecycle.CurrentGeneration, "synthetic", Plan(count, length)));
        Assert.Null(lifecycle.GetActiveScope());
        Assert.True(publisher.TryPublish(lifecycle.CurrentGeneration, "synthetic", Plan(2, 8)));
    }

    [Fact]
    public async Task ADecisionTooLargeToKeepIsShownAsNotProtected_NotAsAwaitingAChoice()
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

        Assert.False(lifecycle.HasActiveScope);
        Assert.Equal(ClipboardDiagnosticTerminalReason.DecisionTooLarge, recorder.Events.Last(e => e.Stage == ClipboardDiagnosticStage.AttemptTerminal).Terminal);
        Assert.True(status.Current.UnresolvedFailure);
        Assert.NotEqual(Privon.Core.ProtectionState.NeedsDecision, status.Current.State);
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
