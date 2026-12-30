using System.Collections;
using System.Reflection;
using Privon.App;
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
}
