using System.Security.Cryptography;
using System.Text;

namespace Privon.Connect;

/// <summary>The texts PRIVON has checked in front of a supported target, kept as hashes in memory only, for the Chrome paste check
/// (docs/app-connections.md §5). Line ends are compared as "\n": the browser gives pasted text that way. An entry holds only under the protection
/// settings it was checked with: <paramref name="policy"/> names them, and any change makes every earlier entry worthless at once.</summary>
public sealed class PasteLedger(Func<DateTimeOffset> clock, Func<string>? policy = null)
{
    public const int Capacity = 64;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ClockSlack = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly LinkedList<(string Hash, DateTimeOffset At, string Policy)> _entries = [];

    /// <summary>The settings in force now. Taken before a text is checked, so a change during the check is not missed. Unreadable settings match nothing.</summary>
    public string Policy() => Readable() ?? Guid.NewGuid().ToString("N");

    private string? Readable()
    {
        try { return policy?.Invoke() ?? ""; }
        catch (Exception) { return null; }
    }

    public static string HashOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));
    }

    public void Allow(string text, string? policyAtCheck = null)
    {
        var hash = HashOf(text);
        var checkedUnder = policyAtCheck ?? Policy();
        lock (_gate)
        {
            Drop(hash);
            _entries.AddLast((hash, clock(), checkedUnder));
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
        // settings that cannot be read right now (a save in progress) refuse this question and say nothing about the entries
        if (Readable() is not { } current) return false;
        lock (_gate)
        {
            var now = clock();
            // what no longer holds is dropped, so it cannot come back when the settings or the clock are put back
            for (var node = _entries.First; node is not null;)
            {
                var next = node.Next;
                var age = now - node.Value.At;
                if (node.Value.Policy != current || age > Lifetime || age < -ClockSlack) _entries.Remove(node);
                node = next;
            }

            return _entries.Any(e => e.Hash == hash);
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
