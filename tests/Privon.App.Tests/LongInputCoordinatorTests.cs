using System.Collections.Concurrent;
using System.Diagnostics;
using Privon.App;
using Privon.Core;
using Privon.Detection;
using Privon.Windows;

namespace Privon.App.Tests;

// SYNTHETIC DATA ONLY (PRIVON 0.4.3, G1-4). A long unbroken run used to keep the single worker busy for seconds to minutes: a later copy waited unprotected behind it
// and exit failed on the 5-second worker stop timeout. These run the path the product composes -- the real coordinator, processor, default pipeline, generation
// lifecycle and protection-status tracker -- with fakes only where the real parts would touch Windows. No clipboard, key, store or window.
public sealed class LongInputCoordinatorTests
{
    private static readonly string LongRun = new('a', 100_000);          // about five minutes on the previous engine
    private const string Phone = "tel 010-1234-5678";

    // The one part of the real write contract that matters here: a write whose expected sequence is not the current one is refused and changes nothing.
    private sealed class SequencedClipboard : IClipboardWriteTransport
    {
        private readonly object _gate = new();

        public uint Sequence { get; private set; }
        public string Text { get; private set; } = string.Empty;
        public ConcurrentQueue<(uint Expected, bool Applied, string Replacement)> Writes { get; } = new();

        public uint Copy(string text)
        {
            lock (_gate)
            {
                Text = text;
                return ++Sequence;
            }
        }

        public Task<ClipboardWriteResult> WriteTextIfSequenceMatchesAsync(
            ForegroundTargetSnapshot expectedTarget, uint expectedSequence, string replacementText, IClipboardAuthorizationFreshness? authorizationFreshness = null)
        {
            lock (_gate)
            {
                bool applied = expectedSequence == Sequence;
                if (applied)
                {
                    Text = replacementText;
                    Sequence++;
                }

                Writes.Enqueue((expectedSequence, applied, replacementText));
                return Task.FromResult(applied
                    ? ClipboardWriteResult.Success(Sequence)
                    : ClipboardWriteResult.Failure(ClipboardWriteOutcome.SequenceChanged, mutated: false));
            }
        }
    }

    // The real processor; a test may hold its first call so that "a copy made while the scan is running" is a fact, not a timing assumption.
    private sealed class GatedProcessor(IClipboardPrivacyProcessor inner) : IClipboardPrivacyProcessor
    {
        private int _calls;

        public ManualResetEventSlim? HoldFirst { get; init; }
        public TaskCompletionSource FirstEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private void Enter()
        {
            if (Interlocked.Increment(ref _calls) != 1) return;
            FirstEntered.TrySetResult();
            HoldFirst?.Wait(TimeSpan.FromSeconds(30));
        }

        public ClipboardPrivacyProcessingOutcome Process(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
        {
            Enter();
            return inner.Process(expectedTarget, snapshot);
        }

        public ClipboardPrivacyProcessingOutcome ProcessWithAutoProtect(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
        {
            Enter();
            return inner.ProcessWithAutoProtect(expectedTarget, snapshot);
        }
    }

    private sealed class Rig : IDisposable
    {
        public FakeClipboardReadTransport Read { get; } = new();
        public SequencedClipboard Clipboard { get; } = new();
        public ClipboardProtectionStatusTracker Status { get; } = new();
        public ConcurrentQueue<ClipboardProtectionStatus> Seen { get; } = new();
        public GatedProcessor Processor { get; }
        public ClipboardPrivacyCoordinator Coordinator { get; }

        public Rig(ManualResetEventSlim? holdFirst = null)
        {
            Processor = new GatedProcessor(new ClipboardPrivacyProcessor(DetectionPipeline.CreateDefault(), new FakeTrustExceptionProvider())) { HoldFirst = holdFirst };
            Status.Changed += (_, _) => Seen.Enqueue(Status.Current);
            Coordinator = new ClipboardPrivacyCoordinator(
                Read, new FakeForegroundTargetCapture(), Processor, Clipboard, new ClipboardDecisionScopeLifecycle(), new FakeClipboardDecisionSessionPublisher(),
                new ClipboardOperationGate(), new FakeClipboardComposerVerificationHandoff(), new FakeClipboardComposerVerificationInvalidation(), diagnostics: Status);
            Coordinator.Start();
        }

        public void Copy(string text)
        {
            uint sequence = Clipboard.Copy(text);
            Read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(sequence, true, text));
            Read.RaiseChanged(new ClipboardChangeNotification(sequence, true, true));
        }

        public void Dispose()
        {
            try { Coordinator.Dispose(); } catch (InvalidOperationException) { }
            Status.Dispose();
        }
    }

    private static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), "the condition was not reached in time");
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task ACopyMadeWhileALongRunIsBeingScanned_IsProtectedPromptly_AndVerifiedForItOnly()
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold);

        rig.Copy(LongRun);
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        rig.Copy(Phone);
        Assert.Equal(ProtectionState.Scanning, rig.Status.Current.State);      // the new copy is not claimed as protected while it waits

        var watch = Stopwatch.StartNew();
        hold.Set();
        await Until(() => rig.Status.Current.State == ProtectionState.Verified);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
        var write = Assert.Single(rig.Clipboard.Writes);
        Assert.True(write.Applied);
        Assert.DoesNotContain("010-1234-5678", rig.Clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AResultForAnOlderCopy_IsNeverAppliedToTheNewerOne_AndNeverShownAsVerified()
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold);
        const string newer = "nothing personal here";

        rig.Copy(LongRun + " user@example.com");                                // the older copy has something to rewrite
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        rig.Copy(newer);
        hold.Set();
        await Until(() => rig.Status.Current is { State: ProtectionState.Ready, CompletedAttempts: >= 1 });

        Assert.Equal(newer, rig.Clipboard.Text);                                // the newer copy is exactly as the user made it
        Assert.DoesNotContain(rig.Clipboard.Writes, w => w.Applied);
        Assert.DoesNotContain(rig.Seen, s => s.State == ProtectionState.Verified);
    }

    // The scan is held until exit has been asked for, so the whole 100,000-character scan runs while the coordinator is waiting for its worker -- not before.
    [Fact]
    public async Task ExitAskedForBeforeALongScanRuns_StillCompletesWithinTheWorkerStopTimeout()
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold);

        rig.Copy(LongRun);
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var watch = Stopwatch.StartNew();
        var exit = Task.Run(rig.Coordinator.Stop);                              // Stop throws when the worker does not finish within 5 seconds
        await Task.Delay(200);
        Assert.False(exit.IsCompleted);                                         // it is waiting for the worker, which has the scan still to do
        hold.Set();
        await exit.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(watch.Elapsed < ClipboardPrivacyCoordinator.WorkerStopTimeoutContractDefault, watch.Elapsed.ToString());
    }

    // Candidate-DENSE input (not one long run): 100,000 characters holding about 14,000 separate addresses. The shared resolver and the replacement step grow faster than the number
    // of candidates (known and recorded, not changed here); at this size the whole scan takes about a second. The same contract holds as for a long run: a copy made while it is
    // scanned is protected promptly, a result for an older copy is refused and never shown as verified, and exit completes inside the worker stop timeout. (At 400,000 characters and
    // 57,000 candidates the scan takes 17 seconds and exit fails: submitted to the Controller as a separate item.)
    private static readonly string DenseAddresses = string.Concat(Enumerable.Repeat("a@b.in ", 100_000 / 7));

    [Fact]
    public async Task ACopyMadeWhileADenseInputIsBeingScanned_IsProtectedPromptly_AndTheOlderResultIsRefused()
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold);

        rig.Copy(DenseAddresses);
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        rig.Copy(Phone);
        Assert.Equal(ProtectionState.Scanning, rig.Status.Current.State);

        var watch = Stopwatch.StartNew();
        hold.Set();
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 30);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
        Assert.Equal([false, true], rig.Clipboard.Writes.Select(w => w.Applied).ToArray());      // the older result was refused, the newer one applied
        Assert.DoesNotContain("010-1234-5678", rig.Clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExitAskedForDuringADenseInputScan_StillCompletesWithinTheWorkerStopTimeout()
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold);

        rig.Copy(DenseAddresses);
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var watch = Stopwatch.StartNew();
        var exit = Task.Run(rig.Coordinator.Stop);
        await Task.Delay(200);
        Assert.False(exit.IsCompleted);
        hold.Set();
        await exit.WaitAsync(TimeSpan.FromSeconds(15));

        Assert.True(watch.Elapsed < ClipboardPrivacyCoordinator.WorkerStopTimeoutContractDefault, watch.Elapsed.ToString());
    }
}
