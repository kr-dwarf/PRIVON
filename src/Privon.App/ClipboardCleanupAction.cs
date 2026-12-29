namespace Privon.App;

internal enum CleanupResult { Replaced, NothingToProtect, ClipboardUnavailable, WriteFailed }

internal sealed class ClipboardCleanupAction
{
    public ClipboardCleanupAction(
        IClipboardReadTransport read, IClipboardWriteTransport write, IClipboardOperationGate gate, IForegroundTargetCapture capture,
        ClipboardPrivacyProcessor processor, Action<uint> noteOwnWrite, Func<TimeSpan, Task>? delay = null)
    {
    }

    public Task<CleanupResult> ReplaceWithProtectedAsync() => throw new NotImplementedException();
    public Task<bool> HoldsPersonalInformationAsync(uint sequence) => throw new NotImplementedException();
}
