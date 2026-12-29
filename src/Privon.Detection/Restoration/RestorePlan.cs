using Privon.Core;

namespace Privon.Detection.Restoration;

public sealed record RestoreOptions(bool IncludeLinksAndCode = false, bool IncludeLevel3 = false);

public enum RestoreItemStatus
{
    /// <summary>The token is replaced by the value it stands for.</summary>
    Restored,
    /// <summary>Another session's letters.</summary>
    OtherSession,
    /// <summary>This session's letters, but a number that no confirmed write carried.</summary>
    Unknown,
    /// <summary>A token without session letters (0.4.x): never restored.</summary>
    Legacy,
    /// <summary>This session's letters outside a well-formed token.</summary>
    Malformed,
    InLink,
    InCode,
    Level3Held,
    /// <summary>A token of this session whose value was not kept because the session had reached a limit (docs/lifetime.md §3).</summary>
    NotKept,
}

/// <summary>One occurrence in the text. <see cref="Value"/> is personal information: it is shown to the user and written to the clipboard, never logged.</summary>
public sealed record RestoreItem(int Start, int Length, string Token, RestoreItemStatus Status, string? Value, RiskLevel? Level)
{
    public override string ToString() => $"{nameof(RestoreItem)} {{ Status = {Status}, Start = {Start}, Length = {Length} }}";
}

public sealed record RestorePlan(string ResultText, IReadOnlyList<RestoreItem> Items)
{
    public int RestoredCount => Items.Count(item => item.Status == RestoreItemStatus.Restored);

    public override string ToString() => $"{nameof(RestorePlan)} {{ Items = {Items.Count}, Restored = {RestoredCount} }}";
}
