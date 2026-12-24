using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Privon.Connect;

namespace Privon.App;

/// <summary>The local channel between <c>PRIVON.exe --hook claude-code</c> and the running PRIVON: current user only, one request per connection.</summary>
internal static class HookPipeName
{
    public static string? ForThisCopy()
    {
        var sid = WindowsIdentity.GetCurrent().User?.Value;
        var path = Environment.ProcessPath;
        if (sid is null || path is null) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sid + "|" + path.ToUpperInvariant()));
        return "PRIVON.hook." + Convert.ToHexString(hash, 0, 16);
    }
}

internal sealed class HookPipeServer : IDisposable
{
    private const int MaxAtOnce = 8;
    private static readonly TimeSpan RequestLimit = TimeSpan.FromSeconds(25);

    private readonly string _name;
    private readonly Func<string, HookAnswer> _answer;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _slots = new(MaxAtOnce, MaxAtOnce);

    private HookPipeServer(string name, Func<string, HookAnswer> answer)
    {
        _name = name;
        _answer = answer;
        _ = Task.Run(AcceptAsync);
    }

    public static HookPipeServer? StartOrNull(string? name, Func<string, HookAnswer> answer) => name is null ? null : new HookPipeServer(name, answer);

    private async Task AcceptAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                await _slots.WaitAsync(_cts.Token).ConfigureAwait(false);
                pipe = new NamedPipeServerStream(
                    _name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly, inBufferSize: 4096, outBufferSize: 4096);
                await pipe.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                var connected = pipe;
                _ = Task.Run(() => ServeAsync(connected));
            }
            catch (OperationCanceledException)
            {
                pipe?.Dispose();
                return;
            }
            catch (Exception)
            {
                pipe?.Dispose();
                try { _slots.Release(); }
                catch (SemaphoreFullException) { }
                await Task.Delay(500).ConfigureAwait(false);   // a failing pipe is retried, not given up on
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            limit.CancelAfter(RequestLimit);
            var request = await HookRelay.ReadAsync(pipe, limit.Token).ConfigureAwait(false);
            await HookRelay.WriteAsync(pipe, HookRelay.Serialize(_answer(request)), limit.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // no answer: the hook program blocks
        }
        finally
        {
            pipe.Dispose();
            _slots.Release();
        }
    }

    public void Dispose() => _cts.Cancel();
}

/// <summary>The hook program's whole job: hand the input to the running PRIVON and print its answer. Every failure blocks (exit code 2).</summary>
internal static class HookClient
{
    // English only: the hook program does not open the settings store, so it does not know the screen language.
    public const string Unreachable = "PRIVON: could not check this, so it was blocked. Is PRIVON running?";

    public static int Run(string[] args, Stream input, Stream output, Stream error, string? pipeName)
    {
        try
        {
            if (args is not ["--hook", "claude-code"] || pipeName is null) return Block(error);
            return RunAsync(input, output, error, pipeName).GetAwaiter().GetResult();
        }
        catch (Exception)
        {
            return Block(error);
        }
    }

    private static async Task<int> RunAsync(Stream input, Stream output, Stream error, string pipeName)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, limit.Token).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > HookRelay.MaxBytes) return Block(error);
            buffer.Write(chunk, 0, read);
        }

        var request = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(buffer.GetBuffer(), 0, (int)buffer.Length).TrimStart('﻿');

        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(3000, limit.Token).ConfigureAwait(false);
        await HookRelay.WriteAsync(pipe, request, limit.Token).ConfigureAwait(false);
        if (HookRelay.Deserialize(await HookRelay.ReadAsync(pipe, limit.Token).ConfigureAwait(false)) is not { } answer) return Block(error);

        Write(output, answer.Stdout);
        Write(error, answer.Stderr);
        return answer.ExitCode;
    }

    private static int Block(Stream error)
    {
        Write(error, Unreachable);
        return 2;
    }

    private static void Write(Stream stream, string text)
    {
        if (text.Length == 0) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        stream.Write(bytes);
        stream.Flush();
    }
}
