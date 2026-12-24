using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Privon.Connect;

/// <summary>The wire between the hook program and the running PRIVON: a four-byte length and UTF-8. The request is the hook's input as received; the
/// answer is what the hook program must print and exit with. A frame that is too long or cut short is no answer, and no answer blocks.</summary>
public static class HookRelay
{
    public const int MaxBytes = 4 * 1024 * 1024;

    public static async Task WriteAsync(Stream stream, string payload, CancellationToken cancellationToken)
    {
        var body = Encoding.UTF8.GetBytes(payload);
        if (body.Length > MaxBytes) throw new InvalidDataException("The hook message is too long.");
        var prefix = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, body.Length);
        await stream.WriteAsync(prefix, cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(body, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<string> ReadAsync(Stream stream, CancellationToken cancellationToken)
    {
        var prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, cancellationToken).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is < 0 or > MaxBytes) throw new InvalidDataException("The hook message has no usable length.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        return Encoding.UTF8.GetString(body);
    }

    public static string Serialize(HookAnswer answer) => JsonSerializer.Serialize(answer);

    public static HookAnswer? Deserialize(string payload)
    {
        try
        {
            var answer = JsonSerializer.Deserialize<HookAnswer>(payload);
            return answer is { ExitCode: 0 or 2, Stdout: not null, Stderr: not null } ? answer : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
