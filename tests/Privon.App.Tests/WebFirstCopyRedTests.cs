using System.Buffers.Binary;
using System.IO.Pipelines;
using System.Text;
using Privon.App;
using Privon.Browser;
using Privon.Core;
using Privon.Windows;

namespace Privon.App.Tests;

// PRE06 QA (co4) -- the first copy brought to a supported site was not protected. The app asked the extension while the state it held was still the one from
// before the window came to the front (or was changing under the question), refused, and never asked again for that copy.
//
// The real coordinator, authorization source, session, manager and registry, against a scripted extension on an in-memory pipe. No browser, window, clipboard or
// timer. Each extension behaviour below is one recorded in the QA evidence or read from the extension sources:
//   recovering -- 0.5.1 of this branch: on a question whose answer differs from what PRIVON was told, StateInvalidate, ChallengeResponse, StateAssert.
//   racing     -- any version: the window-focus event arrives with the question: StateInvalidate, StateAssert, ChallengeResponse.
//   late event -- published 0.3.2, 0.3.3, main's 0.5.1: the answer first, the focus event after it.
//   stale      -- the same versions when no focus event comes: they answer and tell nothing.
//   lagging    -- the question arrives before the browser counts itself focused: NotFocused answered, the focus event after it.
public class WebFirstCopyRedTests
{
    private const uint BrowserPid = 5100;
    private const string Origin = "https://claude.ai";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(5);

    private static readonly ForegroundTargetSnapshot Chrome = new(IsResolved: true, ProcessId: BrowserPid, ProcessName: "chrome",
        PackageIdentity: PackageIdentityResolution.NoPackage, PackageFamilyName: null,
        ExecutableSignature: ExecutableSignatureResolution.Trusted, SignerOrganization: "Google LLC");

    private static readonly ForegroundTargetSnapshot Notepad = new(IsResolved: true, ProcessId: 11664, ProcessName: "Notepad",
        PackageIdentity: PackageIdentityResolution.Resolved, PackageFamilyName: null,
        ExecutableSignature: ExecutableSignatureResolution.Trusted, SignerOrganization: "Microsoft Corporation");

    [Theory]
    [InlineData("recovering")]
    [InlineData("racing")]
    [InlineData("late event")]
    [InlineData("lagging")]
    public async Task TheCopyBroughtToTheSite_IsProtected_OnceTheStateHasSettled(string behaviour)
    {
        await using var rig = await Rig.CreateAsync(behaviour);
        await rig.CopyElsewhereAsync();

        await rig.BringBrowserToFrontAsync();

        Assert.Equal(1, rig.Writes.CallCount);                 // RED today: 0
        Assert.Equal(2, rig.Extension.Challenges);             // the refused question and one new one
    }

    [Fact]
    public async Task AStateThatNeverSettles_IsAskedAFewTimes_ThenLeftUnprotectedAndStillPending()
    {
        await using var rig = await Rig.CreateAsync("stale");
        await rig.CopyElsewhereAsync();

        await rig.BringBrowserToFrontAsync();

        Assert.Equal(0, rig.Writes.CallCount);                 // never written without a state PRIVON was told
        Assert.Equal(0, rig.Transport.ReadCallCount);          // and the clipboard is not even read
        Assert.Equal(4, rig.Extension.Challenges);             // RED today: 1 -- the first question and three more
        AssertWaited(rig, 700);
        Assert.Equal(ClipboardEvaluationState.NotEvaluated, rig.Lifecycle.EvaluationState);
    }

    // A browser that goes on saying it is not focused (its own developer tools in front, say) is asked the same few times and no more.
    [Fact]
    public async Task AnAnswerThatStaysNotFocused_IsAskedAFewTimesOnly()
    {
        await using var rig = await Rig.CreateAsync("not focused");
        await rig.CopyElsewhereAsync();

        await rig.BringBrowserToFrontAsync();

        Assert.Equal(4, rig.Extension.Challenges);
        Assert.Equal(0, rig.Writes.CallCount);
        AssertWaited(rig, 700);
    }

    // The pauses are taken in short slices, so a newer item is noticed without waiting one out.
    private static void AssertWaited(Rig rig, int milliseconds)
    {
        var waits = rig.Delays.RequestedDurations.Select(d => (int)d.TotalMilliseconds).ToArray();
        Assert.Equal(milliseconds, waits.Sum());
        Assert.All(waits, wait => Assert.InRange(wait, 1, 50));
    }

    // The refusals that are not about the state being behind are answered once.
    [Theory]
    [InlineData("another page")]
    [InlineData("unsupported")]
    [InlineData("silent")]
    public async Task ARefusalThatIsNotOfStateOnly_IsNotAskedAgain(string behaviour)
    {
        await using var rig = await Rig.CreateAsync(behaviour);
        await rig.CopyElsewhereAsync();

        await rig.BringBrowserToFrontAsync();

        Assert.Equal(1, rig.Extension.Challenges);
        Assert.Empty(rig.Delays.RequestedDurations);
        Assert.Equal(0, rig.Writes.CallCount);
    }

    [Fact]
    public async Task ACopyLeftUnprotected_IsProtectedByALaterSwitch_OnceTheStateIsTold()
    {
        await using var rig = await Rig.CreateAsync("stale");
        await rig.CopyElsewhereAsync();
        await rig.BringBrowserToFrontAsync();

        await rig.Extension.FocusEventArrivesAsync();
        await rig.BringBrowserToFrontAsync();

        Assert.Equal(1, rig.Writes.CallCount);
        Assert.Equal(5, rig.Extension.Challenges);
    }

    private sealed class Rig : IAsyncDisposable
    {
        public required ClipboardPrivacyCoordinator Coordinator { get; init; }
        public required ScriptedExtension Extension { get; init; }
        public required FakeClipboardReadTransport Transport { get; init; }
        public required FakeClipboardWriteTransport Writes { get; init; }
        public required SettlingDelay Delays { get; init; }
        public required ClipboardDecisionScopeLifecycle Lifecycle { get; init; }
        public required ClipboardOperationGate Gate { get; init; }
        public required Front Window { get; init; }
        public required Signal Trigger { get; init; }
        public required WebChannelRegistry Registry { get; init; }

        public static async Task<Rig> CreateAsync(string behaviour)
        {
            var registry = new WebChannelRegistry();
            var manager = new WebChannelManager(registry);
            var extension = await ScriptedExtension.ConnectAsync(behaviour, registry, manager);
            var window = new Front { Current = Notepad };
            var source = new WebClipboardAuthorizationSource(manager, registry, window, new OneEpoch());

            var transport = new FakeClipboardReadTransport
            {
                NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(296, true, "synthetic clipboard text")),
            };
            var processor = new FakeClipboardPrivacyProcessor
            {
                ResultToReturn = new ClipboardPrivacyProcessingResult(1, 0, 1, 0, 0),
                WritePlanToReturn = new ClipboardWritePlan("protected replacement"),
            };
            var writes = new FakeClipboardWriteTransport { NextResult = ClipboardWriteResult.Success(7) };
            var delays = new SettlingDelay(extension);
            var lifecycle = new ClipboardDecisionScopeLifecycle();
            var gate = new ClipboardOperationGate();
            var trigger = new Signal();
            var coordinator = new ClipboardPrivacyCoordinator(
                transport, window, processor, writes, lifecycle, new ClipboardDecisionSessionPublisher(lifecycle), gate,
                new FakeClipboardComposerVerificationHandoff(), new FakeClipboardComposerVerificationInvalidation(),
                stopTimeoutOverride: null, diagnostics: new FakeClipboardDiagnosticRecorder(), foregroundTrigger: trigger, retryDelay: delays,
                webAuthorizationSource: source);
            coordinator.Start();

            return new Rig
            {
                Registry = registry,
                Coordinator = coordinator, Extension = extension, Transport = transport, Writes = writes, Delays = delays,
                Lifecycle = lifecycle, Gate = gate, Window = window, Trigger = trigger,
            };
        }

        public async Task CopyElsewhereAsync()
        {
            Transport.RaiseChanged(new ClipboardChangeNotification(296, HasReliableSequence: true, HasUnicodeText: true));
            await WaitAsync(() => Window.Captures >= 1);
            await QuiesceAsync();
        }

        public async Task BringBrowserToFrontAsync()
        {
            int before = Window.Captures;
            Window.Current = Chrome;
            Trigger.Raise();
            await WaitAsync(() => Window.Captures > before);
            await QuiesceAsync();
        }

        // The worker holds the gate for a whole item, its new questions included.
        private async Task QuiesceAsync()
        {
            await Gate.WaitAsync();
            Gate.Release();
        }

        private static async Task WaitAsync(Func<bool> condition)
        {
            var deadline = DateTime.UtcNow + WaitTimeout;
            while (!condition())
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition was not met within the timeout.");
                await Task.Delay(10);
            }
        }

        public async ValueTask DisposeAsync()
        {
            Coordinator.Stop();
            await Extension.DisposeAsync();
        }
    }

    private sealed class SettlingDelay(ScriptedExtension extension) : IClipboardRetryDelay
    {
        public List<TimeSpan> RequestedDurations { get; } = [];

        public Task DelayAsync(TimeSpan duration)
        {
            RequestedDurations.Add(duration);
            return extension.SettledAsync();
        }
    }

    private sealed class Front : IForegroundTargetCapture
    {
        private int _captures;

        public volatile Holder Held = new(default);

        public ForegroundTargetSnapshot Current { get => Held.Snapshot; set => Held = new Holder(value); }

        public int Captures => Volatile.Read(ref _captures);

        public ForegroundTargetSnapshot Capture()
        {
            Interlocked.Increment(ref _captures);
            return Current;
        }

        public sealed record Holder(ForegroundTargetSnapshot Snapshot);
    }

    private sealed class OneEpoch : IForegroundEpochSource
    {
        public long CurrentEpoch => 1;
    }

    private sealed class Signal : IClipboardForegroundTrigger
    {
        public event EventHandler? Changed;

        public void Start() { }

        public void Stop() { }

        public void Raise() => Changed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Binding : IWebBrowserHostBinding
    {
        public uint BrowserProcessId => BrowserPid;
        public string? BrowserProcessName => "chrome";
        public PackageIdentityResolution BrowserPackageIdentity => PackageIdentityResolution.NoPackage;
        public ExecutableSignatureResolution BrowserExecutableSignature => ExecutableSignatureResolution.Trusted;
        public string? BrowserSignerOrganization => "Google LLC";
        public RetainedProcessLiveness CheckLiveness() => RetainedProcessLiveness.Alive;
        public void Dispose() { }
    }

    private sealed class DuplexStream(Stream read, Stream write) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => read.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => read.ReadAsync(buffer, cancellationToken);
        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => write.WriteAsync(buffer, offset, count, cancellationToken);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => write.WriteAsync(buffer, cancellationToken);
        public override Task FlushAsync(CancellationToken cancellationToken) => write.FlushAsync(cancellationToken);
        public override void Flush() => write.Flush();
        public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);
        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { read.Dispose(); write.Dispose(); }
            base.Dispose(disposing);
        }
    }

    // The extension side of the wire. It connects while the browser window is not in front, so PRIVON is first told NotFocused -- the state every unprotected
    // first copy of the QA run started from.
    private sealed class ScriptedExtension : IAsyncDisposable
    {
        private readonly Stream _fromApp;
        private readonly Stream _toApp;
        private readonly WebChannelSession _session;
        private readonly string _behaviour;
        private WebChannelRegistry _registry = null!;
        private Task _answering = Task.CompletedTask;
        private bool _toldFocused;
        private int _challenges;

        private ScriptedExtension(string behaviour, WebChannelSession session, Stream fromApp, Stream toApp)
        {
            _behaviour = behaviour;
            _session = session;
            _fromApp = fromApp;
            _toApp = toApp;
        }

        public int Challenges => Volatile.Read(ref _challenges);

        public static async Task<ScriptedExtension> ConnectAsync(string behaviour, WebChannelRegistry registry, WebChannelManager manager)
        {
            var inbound = new Pipe();
            var outbound = new Pipe();
            var transport = new DuplexStream(inbound.Reader.AsStream(), outbound.Writer.AsStream());
            var lease = await new WebSessionAdmissionBudget(8).AcquireAsync();
            var session = new WebChannelSession(transport, new Binding(), registry, lease, manager);
            var extension = new ScriptedExtension(behaviour, session, outbound.Reader.AsStream(), inbound.Writer.AsStream()) { _registry = registry };

            session.Start();
            await extension.SendAsync("{\"v\":1,\"type\":\"Hello\"}");
            var ack = await extension.ReadAsync();
            Assert.Equal(WebProtocolMessageType.HelloAck, ack!.Value.Type);
            await extension.AssertStateAsync("NotFocused");

            long channel = session.ChannelId!.Value;
            var deadline = DateTime.UtcNow + WaitTimeout;
            while (!(manager.TryGetAcceptedSession(BrowserPid, out _) && registry.TryGetCurrentEvidence(channel, out var evidence) && evidence.BrowserFocus == BrowserFocus.NotFocused))
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("The session did not take the first state.");
                await Task.Delay(10);
            }

            extension._answering = extension.AnswerAsync();
            return extension;
        }

        private async Task AnswerAsync()
        {
            while (await ReadAsync() is { } message)
            {
                if (message.Type != WebProtocolMessageType.ChallengeRequest) continue;
                Interlocked.Increment(ref _challenges);
                string response = $"{{\"v\":1,\"type\":\"ChallengeResponse\",\"nonce\":\"{message.Nonce}\",\"focus\":\"Focused\",\"originResolution\":\"Resolved\",\"origin\":\"{Origin}\"}}";

                switch (_toldFocused ? "told" : _behaviour)
                {
                    case "lagging":
                        await SendAsync(response.Replace("\"Focused\"", "\"NotFocused\""));
                        await SendAsync("{\"v\":1,\"type\":\"StateInvalidate\"}");
                        await TellFocusedAsync();
                        break;
                    case "silent":
                        break;
                    case "not focused":
                        await SendAsync(response.Replace("\"Focused\"", "\"NotFocused\""));
                        break;
                    case "another page":
                        await SendAsync(response.Replace(Origin, "https://example.com"));
                        break;
                    case "unsupported":
                        await SendAsync($"{{\"v\":1,\"type\":\"ChallengeResponse\",\"nonce\":\"{message.Nonce}\",\"focus\":\"Focused\",\"originResolution\":\"Unsupported\"}}");
                        break;
                    case "recovering":
                        await SendAsync("{\"v\":1,\"type\":\"StateInvalidate\"}");
                        await SendAsync(response);
                        await TellFocusedAsync();
                        break;
                    case "racing":
                        await SendAsync("{\"v\":1,\"type\":\"StateInvalidate\"}");
                        await TellFocusedAsync();
                        await SendAsync(response);
                        break;
                    case "late event":
                        await SendAsync(response);
                        await SendAsync("{\"v\":1,\"type\":\"StateInvalidate\"}");
                        await TellFocusedAsync();
                        break;
                    default:
                        await SendAsync(response);
                        break;
                }
            }
        }

        public async Task FocusEventArrivesAsync()
        {
            await SendAsync("{\"v\":1,\"type\":\"StateInvalidate\"}");
            await TellFocusedAsync();
            await SettledAsync();
        }

        // A pause stands for real time passing: by its end PRIVON has taken whatever this behaviour sends about the new state.
        public async Task SettledAsync()
        {
            if (_behaviour is not ("recovering" or "racing" or "late event" or "lagging") && !_toldFocused) return;
            long channel = _session.ChannelId!.Value;
            var deadline = DateTime.UtcNow + WaitTimeout;
            while (!(_registry.TryGetCurrentEvidence(channel, out var evidence) && evidence.BrowserFocus == BrowserFocus.Focused))
            {
                if (DateTime.UtcNow > deadline) throw new TimeoutException("The session did not take the new state.");
                await Task.Delay(10);
            }
        }

        private async Task TellFocusedAsync()
        {
            await AssertStateAsync("Focused");
            _toldFocused = true;
        }

        private Task AssertStateAsync(string focus) =>
            SendAsync($"{{\"v\":1,\"type\":\"StateAssert\",\"focus\":\"{focus}\",\"originResolution\":\"Resolved\",\"origin\":\"{Origin}\"}}");

        private async Task SendAsync(string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes(json);
            byte[] frame = new byte[4 + payload.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(frame, (uint)payload.Length);
            payload.CopyTo(frame, 4);
            await _toApp.WriteAsync(frame);
            await _toApp.FlushAsync();
        }

        private async Task<WebProtocolMessage?> ReadAsync()
        {
            byte[] prefix = new byte[4];
            if (await _fromApp.ReadAtLeastAsync(prefix, 4, throwOnEndOfStream: false) < 4) return null;
            int length = (int)BinaryPrimitives.ReadUInt32LittleEndian(prefix);
            byte[] frame = new byte[4 + length];
            prefix.CopyTo(frame, 0);
            await _fromApp.ReadExactlyAsync(frame.AsMemory(4, length));
            Assert.Equal(WebFrameDecodeStatus.Ok, WebFrameDecoder.Decode(frame, out var message));
            return message;
        }

        public async ValueTask DisposeAsync()
        {
            _session.Close();
            await _answering.WaitAsync(WaitTimeout);
        }
    }
}
