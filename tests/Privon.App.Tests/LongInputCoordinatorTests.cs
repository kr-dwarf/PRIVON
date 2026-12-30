using System.Collections.Concurrent;
using System.Diagnostics;
using Privon.App;
using Privon.BrProductIntegration;
using Privon.AuProductIntegration;
using Privon.CaProductIntegration;
using Privon.Core;
using Privon.Detection;
using Privon.Detection.Scope;
using Privon.InProductIntegration;
using Privon.JpProductIntegration;
using Privon.Storage;
using Privon.UkProductIntegration;
using Privon.UsProductIntegration;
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
        public TimeSpan? FirstScan { get; private set; }   // how long the held first call scanned once released

        private bool _first = true;

        private ClipboardPrivacyProcessingOutcome Timed(Func<ClipboardPrivacyProcessingOutcome> scan)
        {
            var first = _first;
            _first = false;
            var watch = Stopwatch.StartNew();
            var outcome = scan();
            if (first) FirstScan = watch.Elapsed;
            return outcome;
        }

        private void Enter()
        {
            if (Interlocked.Increment(ref _calls) != 1) return;
            FirstEntered.TrySetResult();
            HoldFirst?.Wait(TimeSpan.FromSeconds(30));
        }

        public ClipboardPrivacyProcessingOutcome Process(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
        {
            Enter();
            return Timed(() => inner.Process(expectedTarget, snapshot));
        }

        public ClipboardPrivacyProcessingOutcome ProcessWithAutoProtect(ForegroundTargetSnapshot expectedTarget, ClipboardTextSnapshot snapshot)
        {
            Enter();
            return Timed(() => inner.ProcessWithAutoProtect(expectedTarget, snapshot));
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

        public Rig(ManualResetEventSlim? holdFirst = null, DetectionPipeline? pipeline = null)
        {
            Processor = new GatedProcessor(new ClipboardPrivacyProcessor(pipeline ?? DetectionPipeline.CreateDefault(), new FakeTrustExceptionProvider())) { HoldFirst = holdFirst };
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

    // A missed stop timeout failed once on a shared runner with nothing to say why (2026-12-24). The bound is the same; a failure now says whether the scan itself was slow.
    private static async Task ExitFinishes(Rig rig, Task exit, Stopwatch watch, int seconds)
    {
        try
        {
            await exit.WaitAsync(TimeSpan.FromSeconds(seconds));
        }
        catch (InvalidOperationException ex)
        {
            var scan = rig.Processor.FirstScan is { } done ? done.ToString() : "still running";
            Assert.Fail($"{ex.Message} First scan: {scan}; exit had waited {watch.Elapsed}.");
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
        await ExitFinishes(rig, exit, watch, 10);

        Assert.True(watch.Elapsed < ClipboardPrivacyCoordinator.WorkerStopTimeoutContractDefault, watch.Elapsed.ToString());
    }

    // Candidate-DENSE input (not one long run): about 7,000 to 57,000 separate addresses in 50,000 to 400,000 characters. The shared resolvers and the replacement step used to grow
    // faster than the number of candidates (0.4.4: made near-linear, results identical); at 400,000 characters the scan took 17 seconds (34 with the country packs on) and exit failed on
    // the worker stop timeout. The same contract holds as for a long run: a copy made while it is scanned is protected promptly, a result for an older copy is refused and never shown as
    // verified, and exit completes inside the worker stop timeout.
    private sealed class On : ICountrySettingSource, IUsActivationSource, IJpActivationSource, IUkActivationSource, IBrActivationSource, IInActivationSource, ICaActivationSource, IAuActivationSource
    {
        CountrySettingObservation ICountrySettingSource.Read() => CountrySettingObservation.AuthenticatedOn;
        CountryChoiceState IUsActivationSource.Read() => CountryChoiceState.On;
        CountryChoiceState IJpActivationSource.Read() => CountryChoiceState.On;
        CountryChoiceState IUkActivationSource.Read() => CountryChoiceState.On;
        CountryChoiceState IBrActivationSource.Read() => CountryChoiceState.On;
        CountryChoiceState IInActivationSource.Read() => CountryChoiceState.On;
        CountryChoiceState ICaActivationSource.Read() => CountryChoiceState.On;
        CountryChoiceState IAuActivationSource.Read() => CountryChoiceState.On;
    }

    // The product's own composition with every country pack on (the opt-in family resolver path), as opposed to the default pipeline.
    private static DetectionPipeline AllPacks()
    {
        var on = new On();
        var us = UsGatedOptInOwner.Create(on, on, UsAuthoritySet.Production);
        var jp = JpGatedOptInOwner.Create(us, on, on, on);
        var uk = UkGatedOptInOwner.Create(us, jp, on, on, on, on);
        var br = BrGatedOptInOwner.Create(us, jp, uk, on, on, on, on, on);
        var india = InGatedOptInOwner.Create(us, jp, uk, br, on, on, on, on, on, on);
        var canada = CaGatedOptInOwner.Create(us, jp, uk, br, india, on, on, on, on, on, on, on);
        return AuGatedOptInOwner.Create(us, jp, uk, br, india, canada, on, on, on, on, on, on, on, on).CurrentPipeline();
    }

    private static DetectionPipeline PipelineFor(string kind) => kind == "default" ? DetectionPipeline.CreateDefault() : AllPacks();

    private static string DenseAddresses(int characters) => string.Concat(Enumerable.Repeat("a@b.in ", characters / 7));

    [Theory]
    [InlineData(50_000, "default")]
    [InlineData(100_000, "default")]
    [InlineData(400_000, "default")]
    [InlineData(50_000, "allpacks")]
    [InlineData(100_000, "allpacks")]
    [InlineData(400_000, "allpacks")]
    public async Task ACopyMadeWhileADenseInputIsBeingScanned_IsProtectedPromptly_AndTheOlderResultIsRefused(int characters, string pipeline)
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold, PipelineFor(pipeline));

        rig.Copy(DenseAddresses(characters));
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        rig.Copy(Phone);
        Assert.Equal(ProtectionState.Scanning, rig.Status.Current.State);

        var watch = Stopwatch.StartNew();
        hold.Set();
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 60);

        Console.WriteLine($"DENSE follow-up {pipeline} {characters}: {watch.Elapsed.TotalSeconds:F1}s from the release of the held scan");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
        Assert.Equal([false, true], rig.Clipboard.Writes.Select(w => w.Applied).ToArray());      // the older result was refused, the newer one applied
        Assert.DoesNotContain("010-1234-5678", rig.Clipboard.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(50_000, "default")]
    [InlineData(100_000, "default")]
    [InlineData(400_000, "default")]
    [InlineData(50_000, "allpacks")]
    [InlineData(100_000, "allpacks")]
    [InlineData(400_000, "allpacks")]
    public async Task ExitAskedForDuringADenseInputScan_StillCompletesWithinTheWorkerStopTimeout(int characters, string pipeline)
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold, PipelineFor(pipeline));

        rig.Copy(DenseAddresses(characters));
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var watch = Stopwatch.StartNew();
        var exit = Task.Run(rig.Coordinator.Stop);
        await Task.Delay(200);
        Assert.False(exit.IsCompleted);
        hold.Set();
        await ExitFinishes(rig, exit, watch, 60);

        Console.WriteLine($"DENSE exit {pipeline} {characters}: {watch.Elapsed.TotalSeconds:F1}s");
        Assert.True(watch.Elapsed < ClipboardPrivacyCoordinator.WorkerStopTimeoutContractDefault, watch.Elapsed.ToString());
    }

    [Fact]
    public async Task ADenseInputIsReplacedInFullAndNothingOfTheOriginalSurvives()
    {
        using var rig = new Rig(pipeline: AllPacks());
        rig.Copy(DenseAddresses(100_000));
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 60);

        Assert.DoesNotContain("a@b.in", rig.Clipboard.Text, StringComparison.Ordinal);
        Assert.Equal(100_000 / 7, rig.Clipboard.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    // Dense values glued to the next line through an address (partly overlapping values; the shape that once chained the whole text into one overlap group): exit and a later copy
    // are still within the worker stop timeout with every pack on.
    [Theory]
    [InlineData("Rua das Flores, 123@a.in.")]
    [InlineData("CNPJ: 11.222.333/0001-81@mail.test ")]
    [InlineData("Flat 1, MG Road, Pune 411001@a.in.")]
    [InlineData("Flat 1, MG Road, Pune 411001@a.in.Rua das Flores, 123@a.in.")]
    [InlineData("123 Main St, Toronto ON M5V 2T6@a.ca.")]
    [InlineData("SIN: 123 456 782@a.ca ")]
    [InlineData("Tel: +1 416 555 0199@a.ca ")]
    [InlineData("Account: 1234567@a.ca ")]
    [InlineData("Passport: AB123456@a.ca.Full name: Marie Tremblay.mt@a.ca ")]
    [InlineData("123 Main St, 123 Main St, 123 Main St, 123 Main St, 123 Main St, ")]
    [InlineData("45 George St, Sydney NSW 2000.au.")]
    [InlineData("TFN: 123 456 782.au ")]
    [InlineData("Tel: +61 412 345 678.au ")]
    [InlineData("Account: 12345678.au ")]
    [InlineData("Passport: N1234567.au.Full name: Jane Citizen.jc.au ")]
    [InlineData("45 George St, 45 George St, 45 George St, 45 George St, 45 George St, ")]
    public async Task ExitAskedForDuringADenseGluedInputScan_StillCompletesWithinTheWorkerStopTimeout(string unit)
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold, AllPacks());

        rig.Copy(string.Concat(Enumerable.Repeat(unit, 400_000 / unit.Length)));
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var watch = Stopwatch.StartNew();
        var exit = Task.Run(rig.Coordinator.Stop);
        await Task.Delay(200);
        hold.Set();
        await ExitFinishes(rig, exit, watch, 60);

        Assert.True(watch.Elapsed < ClipboardPrivacyCoordinator.WorkerStopTimeoutContractDefault, watch.Elapsed.ToString());
    }

    // Canadian values written densely (candidate-dense input for the Canada cores): a copy made while one is scanned is protected promptly and exit stays within the timeout.
    [Theory]
    [InlineData(50_000, "123 Main St, Toronto ON M5V 2T6 ")]
    [InlineData(100_000, "123 Main St, Toronto ON M5V 2T6 ")]
    [InlineData(400_000, "123 Main St, Toronto ON M5V 2T6 ")]
    [InlineData(400_000, "SIN: 123 456 782 ")]
    [InlineData(400_000, "Tel: 416-555-0199 ")]
    [InlineData(400_000, "Full name: Marie Tremblay\n")]
    public async Task ACopyMadeWhileADenseCanadianInputIsBeingScanned_IsProtectedPromptly_AndExitIsWithinTheTimeout(int characters, string unit)
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold, AllPacks());

        rig.Copy(string.Concat(Enumerable.Repeat(unit, characters / unit.Length)));
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        rig.Copy(Phone);
        Assert.Equal(ProtectionState.Scanning, rig.Status.Current.State);

        var watch = Stopwatch.StartNew();
        hold.Set();
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 60);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
        Assert.Equal([false, true], rig.Clipboard.Writes.Select(w => w.Applied).ToArray());
        Assert.DoesNotContain("010-1234-5678", rig.Clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADenseCanadianInputIsReplacedInFullAndNothingOfTheOriginalSurvives()
    {
        using var rig = new Rig(pipeline: AllPacks());
        const string unit = "SIN: 123 456 782 ";
        rig.Copy(string.Concat(Enumerable.Repeat(unit, 100_000 / unit.Length)));
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 60);

        Assert.DoesNotContain("123 456 782", rig.Clipboard.Text, StringComparison.Ordinal);
    }
    // Australian values written densely (candidate-dense input for the Australia cores): a copy made while one is scanned is protected promptly and exit stays within the timeout.
    [Theory]
    [InlineData(50_000, "45 George St, Sydney NSW 2000 ")]
    [InlineData(100_000, "45 George St, Sydney NSW 2000 ")]
    [InlineData(400_000, "45 George St, Sydney NSW 2000 ")]
    [InlineData(400_000, "TFN: 123 456 782 ")]
    [InlineData(400_000, "Mobile: 0412 345 678 ")]
    [InlineData(400_000, "Full name: Jane Citizen\n")]
    [InlineData(400_000, "On 12 March street fair at 45 George St, Sydney NSW 2000 ")]
    public async Task ACopyMadeWhileADenseAustralianInputIsBeingScanned_IsProtectedPromptly_AndExitIsWithinTheTimeout(int characters, string unit)
    {
        using var hold = new ManualResetEventSlim();
        using var rig = new Rig(hold, AllPacks());

        rig.Copy(string.Concat(Enumerable.Repeat(unit, characters / unit.Length)));
        await rig.Processor.FirstEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        rig.Copy(Phone);
        Assert.Equal(ProtectionState.Scanning, rig.Status.Current.State);

        var watch = Stopwatch.StartNew();
        hold.Set();
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 60);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), watch.Elapsed.ToString());
        Assert.Equal([false, true], rig.Clipboard.Writes.Select(w => w.Applied).ToArray());
        Assert.DoesNotContain("010-1234-5678", rig.Clipboard.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ADenseAustralianInputIsReplacedInFullAndNothingOfTheOriginalSurvives()
    {
        using var rig = new Rig(pipeline: AllPacks());
        const string unit = "TFN: 123 456 782 ";
        rig.Copy(string.Concat(Enumerable.Repeat(unit, 100_000 / unit.Length)));
        await Until(() => rig.Status.Current.State == ProtectionState.Verified, seconds: 60);

        Assert.DoesNotContain("123 456 782", rig.Clipboard.Text, StringComparison.Ordinal);
    }
}
