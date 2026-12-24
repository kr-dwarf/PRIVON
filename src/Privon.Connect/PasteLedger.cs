using System.Security.Cryptography;
using System.Text;

namespace Privon.Connect;

/// <summary>The texts PRIVON has checked in front of a supported target, kept as hashes in memory only, for the Chrome paste check
/// (docs/app-connections.md §5). Line ends are compared as "\n": the browser gives pasted text that way.</summary>
public sealed class PasteLedger(Func<DateTimeOffset> clock)
{
    public const int Capacity = 64;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly object _gate = new();
    private readonly LinkedList<(string Hash, DateTimeOffset At)> _entries = [];

    public static string HashOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    public void Allow(string text)
    {
        var hash = HashOf(text);
        lock (_gate)
        {
            Drop(hash);
            _entries.AddLast((hash, clock()));
            while (_entries.Count > Capacity) _entries.RemoveFirst();
        }
    }

    /// <summary>A text that was checked and found to need protection or a decision is no longer one that may be pasted.</summary>
    public void Forbid(string text)
    {
        var hash = HashOf(text);
        lock (_gate) Drop(hash);
    }

    public bool IsAllowed(string hash)
    {
        lock (_gate)
        {
            var now = clock();
            return _entries.Any(e => e.Hash == hash && now - e.At <= Lifetime);
        }
    }

    public void Clear()
    {
        lock (_gate) _entries.Clear();
    }

    private void Drop(string hash)
    {
        for (var node = _entries.First; node is not null;)
        {
            var next = node.Next;
            if (node.Value.Hash == hash) _entries.Remove(node);
            node = next;
        }
    }
}
