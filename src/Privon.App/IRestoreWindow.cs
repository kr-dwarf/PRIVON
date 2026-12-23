using Privon.Detection.Restoration;

namespace Privon.App;

/// <summary>What the restore / undo window shows. The strings may hold original values: they go to the screen only.</summary>
internal sealed record RestoreWindowModel(string Title, string Message, IReadOnlyList<string> Lines, string? ResultText, bool ShowChoices, bool CanCopy, string CopyLabel)
{
    public override string ToString() => $"{nameof(RestoreWindowModel)} {{ Lines = {Lines.Count}, CanCopy = {CanCopy} }}";
}

internal interface IRestoreWindow
{
    event EventHandler? ChoicesChanged;

    event EventHandler? CopyRequested;

    event EventHandler? Closed;

    RestoreOptions Choices { get; }

    void Show(RestoreWindowModel model);

    void Update(RestoreWindowModel model);

    void SetStatus(string status);

    void Close();
}
