using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// 0.5.0 (docs/restoration.md §6, §8, §10) -- what the coordinator does for restoration: it pauses, it evaluates PRIVON's own copies when asked to, it records a
// write only once it is confirmed, and it keeps trying a busy clipboard for about three seconds.
public sealed class RestorationCoordinatorTests
{
    private sealed class Rig : IDisposable
    {
        public readonly FakeClipboardReadTransport Transport = new();
        public readonly FakeClipboardPrivacyProcessor Processor = new();
        public readonly FakeClipboardWriteTransport Write = new();
        public readonly ClipboardDecisionScopeLifecycle Lifecycle = new();
        public readonly FakeClipboardForegroundTrigger Foreground = new();
        public readonly FakeClipboardRetryDelay Delay = new();
        public readonly FakeForegroundTargetCapture Capture = new();
        public readonly ClipboardPrivacyCoordinator Coordinator;
        public bool Paused;

        public Rig()
        {
            Coordinator = new ClipboardPrivacyCoordinator(
                Transport, Capture, Processor, Write, Lifecycle, new FakeClipboardDecisionSessionPublisher(), new ClipboardOperationGate(),
                new FakeClipboardComposerVerificationHandoff(), new FakeClipboardComposerVerificationInvalidation(),
                foregroundTrigger: Foreground, retryDelay: Delay, isPaused: () => Paused);
            Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(1, true, "synthetic"));
            Coordinator.Start();
        }

        public void Copy() => Transport.RaiseChanged(new ClipboardChangeNotification(1, true, true));

        public void Dispose() => Coordinator.Dispose();
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task WhilePausedNothingIsRead_AndResumingLooksAtTheClipboardAgain()
    {
        using var rig = new Rig { Paused = true };
        rig.Copy();
        await Task.Delay(100);
        Assert.Equal(0, rig.Transport.ReadCallCount);

        rig.Paused = false;
        rig.Coordinator.Reevaluate();
        await WaitUntil(() => rig.Processor.CallCount == 1);
    }

    [Fact]
    public async Task PrivonsOwnCopy_IsEvaluatedWhenASupportedAppComesToTheFront()
    {
        using var rig = new Rig();
        rig.Copy();
        await WaitUntil(() => rig.Processor.CallCount == 1);
        rig.Foreground.Raise();
        await Task.Delay(100);
        Assert.Equal(1, rig.Processor.CallCount);   // already evaluated

        rig.Coordinator.NoteOwnClipboardWrite(2);
        rig.Foreground.Raise();
        await WaitUntil(() => rig.Processor.CallCount == 2);
    }

    // Review I6: a note about PRIVON's own write that arrives after a newer copy must not make that copy stale.
    [Fact]
    public async Task ANoteOlderThanTheLatestCopyIsIgnored()
    {
        using var rig = new Rig { Paused = true };
        rig.Transport.RaiseChanged(new ClipboardChangeNotification(9, true, true));
        var generation = rig.Lifecycle.CurrentGeneration;
        rig.Coordinator.NoteOwnClipboardWrite(5);
        Assert.Equal(generation, rig.Lifecycle.CurrentGeneration);
        rig.Coordinator.NoteOwnClipboardWrite(10);
        Assert.NotEqual(generation, rig.Lifecycle.CurrentGeneration);
        await Task.CompletedTask;
    }

    // 050co1 QA, 01:57: the supported app came to the front, PRIVON began to look at its own restored copy, and the user left before the read. The attempt ends
    // unconfirmed (the copy does hold original values) and stays open: the next time the supported app comes to the front it is looked at again.
    [Fact]
    public async Task ASwitchAwayDuringTheReRead_LeavesTheCopyToBeLookedAtTheNextTime()
    {
        using var rig = new Rig();
        rig.Coordinator.NoteOwnClipboardWrite(2);
        rig.Transport.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.TargetUnavailable);
        rig.Delay.BlockUntilReleased = true;
        rig.Foreground.Raise();
        Assert.True(rig.Delay.WaitUntilEntered(TimeSpan.FromSeconds(5)));
        rig.Capture.SnapshotToReturn = new(IsResolved: true, ProcessId: 7, ProcessName: "synthetic-editor");   // the user left
        rig.Delay.ReleaseNext();
        await WaitUntil(() => rig.Transport.ReadCallCount == 1);
        await Task.Delay(100);
        Assert.Equal(0, rig.Processor.CallCount);

        rig.Delay.BlockUntilReleased = false;
        rig.Capture.SnapshotToReturn = new FakeForegroundTargetCapture().SnapshotToReturn;                     // back to the supported app
        rig.Transport.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(2, true, "synthetic"));
        rig.Foreground.Raise();
        await WaitUntil(() => rig.Processor.CallCount == 1);
    }

    [Theory]
    [InlineData(ClipboardWriteOutcome.Success, 1)]
    [InlineData(ClipboardWriteOutcome.SequenceChanged, 0)]
    public async Task AWriteIsRecordedOnlyWhenConfirmed(ClipboardWriteOutcome outcome, int expected)
    {
        using var rig = new Rig();
        var confirmed = 0;
        rig.Processor.WritePlanToReturn = new ClipboardWritePlan("[전화번호1-KRTWMB]", () => Interlocked.Increment(ref confirmed));
        rig.Write.NextResult = outcome == ClipboardWriteOutcome.Success
            ? ClipboardWriteResult.Success(resultSequence: 2)
            : ClipboardWriteResult.Failure(outcome, mutated: false);

        rig.Copy();
        await WaitUntil(() => rig.Write.CallCount >= 1);
        await Task.Delay(100);
        Assert.Equal(expected, confirmed);
    }

    [Fact]
    public async Task ABusyClipboardIsTriedSevenTimesOverAboutThreeSeconds()
    {
        using var rig = new Rig();
        rig.Transport.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.Busy);

        rig.Copy();
        await WaitUntil(() => rig.Transport.ReadCallCount == 7);
        await Task.Delay(100);
        Assert.Equal(7, rig.Transport.ReadCallCount);
        Assert.Equal([250, 250, 250, 500, 750, 1000], rig.Delay.RequestedDurations.Select(d => (int)d.TotalMilliseconds));
    }
}
