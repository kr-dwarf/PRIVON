using Privon.App;
using Privon.Detection;
using Privon.Detection.Restoration;
using Privon.Windows;

namespace Privon.App.Tests;

// 0.5.0 (docs/restoration.md §4-§8, §13) -- the user's actions on the session memory, over fakes. Synthetic values only.
public sealed class RestorationControllerTests
{
    private const uint Own = 999;
    private const string Phone = "010-0000-1111";

    private sealed class FakePrivateClipboard(FakeClipboardReadTransport read) : IPrivateClipboard
    {
        public List<(string Text, Guid Owner)> Writes { get; } = [];
        public List<(Guid? Owner, string? Replacement)> Replaces { get; } = [];
        public Queue<PrivateCopyOutcome> Outcomes { get; } = new();
        public ClipboardWriteOutcome WriteOutcome { get; set; } = ClipboardWriteOutcome.Success;

        public Task<ClipboardWriteResult> WriteAsync(ForegroundTargetSnapshot expectedTarget, uint expectedSequence, string text, Guid owner)
        {
            if (WriteOutcome != ClipboardWriteOutcome.Success)
                return Task.FromResult(ClipboardWriteResult.Failure(WriteOutcome, mutated: false));
            Writes.Add((text, owner));
            read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(expectedSequence + 1, true, text));
            return Task.FromResult(ClipboardWriteResult.Success(expectedSequence + 1));
        }

        public Task<PrivateCopyOutcome> ReplaceAsync(Guid? owner, string? replacementText)
        {
            lock (Replaces) Replaces.Add((owner, replacementText));
            return Task.FromResult(Outcomes.Count > 0 ? Outcomes.Dequeue() : PrivateCopyOutcome.Replaced);
        }
    }

    private sealed class Rig
    {
        public readonly SessionVault Vault;
        public readonly FakeForegroundTargetCapture Capture = new() { SnapshotToReturn = new(IsResolved: true, ProcessId: Own, ProcessName: "PRIVON") };
        public readonly FakeClipboardReadTransport Read = new();
        public readonly FakePrivateClipboard Clipboard;
        public readonly List<uint> Noted = [];
        public readonly List<RestorationNotice> Notices = [];
        public readonly List<TaskCompletionSource> Delays = [];
        public readonly RestorationController Controller;

        public Rig()
        {
            var letters = new Queue<string>(["KRTWMB", "PLQZXC", "DFGHJK"]);
            Vault = new SessionVault(() => new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), () => letters.Dequeue());
            Clipboard = new FakePrivateClipboard(Read);
            Controller = new RestorationController(Vault, new ClipboardOperationGate(), Capture, Read, Clipboard, Noted.Add,
                (lifetime, cancelled) =>
                {
                    if (lifetime != RestorationController.CopyLifetime) return Task.CompletedTask;
                    var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    cancelled.Register(() => source.TrySetCanceled(cancelled));
                    Delays.Add(source);
                    return source.Task;
                }, Own);
            Controller.Notice += (_, notice) => Notices.Add(notice);
        }

        public void OnClipboard(string text) => Read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(10, true, text));

        // The protected text a confirmed write left behind, as the pipeline records it.
        public string Protect(string raw)
        {
            var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: Vault);
            var outcome = processor.ProcessWithAutoProtect(Capture.SnapshotToReturn, new ClipboardTextSnapshot(5, true, raw));
            outcome.WritePlan!.Confirmed!();
            return outcome.WritePlan.ReplacementText;
        }
    }

    private static readonly RestoreOptions Default = new();

    [Fact]
    public async Task Restore_WritesTheValue_AsAPrivateCopy_AndTakesItBackAfterAMinute()
    {
        var rig = new Rig();
        var token = rig.Protect(Phone);
        rig.OnClipboard($"답변: {token}으로 연락하세요");

        var (result, preview) = await rig.Controller.PreviewAsync();
        Assert.Equal(RestorationResult.Done, result);
        Assert.Equal(1, preview!.Plan.RestoredCount);
        Assert.Equal(RestorationResult.Done, await rig.Controller.RestoreAsync(preview, Default));

        Assert.Equal($"답변: {Phone}로 연락하세요", Assert.Single(rig.Clipboard.Writes).Text);
        Assert.Equal(11u, Assert.Single(rig.Noted));
        Assert.Empty(rig.Clipboard.Replaces);

        Assert.Single(rig.Delays).SetResult();
        await rig.Controller.WaitForCleanupAsync();
        await WaitUntil(() => rig.Clipboard.Replaces.Count == 1);
        Assert.Equal((rig.Clipboard.Writes[0].Owner, $"답변: {token}으로 연락하세요"), rig.Clipboard.Replaces[0]);
    }

    [Fact]
    public async Task Restore_IsRefused_UnlessPrivonsOwnWindowIsInFront()
    {
        var rig = new Rig();
        var token = rig.Protect(Phone);
        rig.OnClipboard(token);
        var (_, preview) = await rig.Controller.PreviewAsync();

        rig.Capture.SnapshotToReturn = new FakeForegroundTargetCapture().SnapshotToReturn;   // a supported AI app
        Assert.Equal(RestorationResult.NotInFront, await rig.Controller.RestoreAsync(preview!, Default));
        rig.Capture.SnapshotToReturn = new(IsResolved: false, ProcessId: 0, ProcessName: null);
        Assert.Equal(RestorationResult.NotInFront, await rig.Controller.RestoreAsync(preview!, Default));
        Assert.Empty(rig.Clipboard.Writes);
    }

    [Fact]
    public async Task Restore_IsRefused_WhenTheClipboardChangedAfterThePreview()
    {
        var rig = new Rig();
        var token = rig.Protect(Phone);
        rig.OnClipboard(token);
        var (_, preview) = await rig.Controller.PreviewAsync();
        rig.OnClipboard(token + " !");
        Assert.Equal(RestorationResult.ClipboardChanged, await rig.Controller.RestoreAsync(preview!, Default));
        Assert.Empty(rig.Clipboard.Writes);
    }

    [Fact]
    public async Task ALock_TakesTheCopyBackAtOnce_AndNothingCanBeRestoredAfterwards()
    {
        var rig = new Rig();
        var token = rig.Protect(Phone);
        rig.OnClipboard(token);
        var (_, preview) = await rig.Controller.PreviewAsync();
        await rig.Controller.RestoreAsync(preview!, Default);

        rig.Vault.Clear();
        await rig.Controller.WaitForCleanupAsync();
        Assert.Equal(token, Assert.Single(rig.Clipboard.Replaces).Replacement);
        Assert.Equal(0, rig.Controller.Plan(token, Default).RestoredCount);
    }

    [Fact]
    public async Task WhenTheClipboardStaysBusy_ItIsEmptiedOnTheLastTry_OrTheUserIsTold()
    {
        var rig = new Rig();
        var token = rig.Protect(Phone);
        rig.OnClipboard(token);
        var (_, preview) = await rig.Controller.PreviewAsync();
        await rig.Controller.RestoreAsync(preview!, Default);
        for (int i = 0; i < 6; i++) rig.Clipboard.Outcomes.Enqueue(PrivateCopyOutcome.Unavailable);

        await rig.Controller.TakeBackAsync();

        Assert.Equal(6, rig.Clipboard.Replaces.Count);
        Assert.Null(rig.Clipboard.Replaces[5].Replacement);
        Assert.Equal(RestorationNotice.CopyMayRemain, Assert.Single(rig.Notices));
    }

    [Fact]
    public async Task Undo_PutsTheOriginalBack_OnlyWhileTheProtectedTextIsStillThere()
    {
        var rig = new Rig();
        var protectedText = rig.Protect("연락 " + Phone);

        rig.OnClipboard("something else");
        Assert.Equal(RestorationResult.ClipboardNoLongerProtected, await rig.Controller.UndoAsync());
        rig.OnClipboard(protectedText);
        Assert.Equal(RestorationResult.Done, await rig.Controller.UndoAsync());
        Assert.Equal("연락 " + Phone, Assert.Single(rig.Clipboard.Writes).Text);
        rig.Vault.Clear();
        await rig.Controller.WaitForCleanupAsync();
        Assert.Equal(protectedText, Assert.Single(rig.Clipboard.Replaces).Replacement);
        Assert.Equal(RestorationResult.NothingToUndo, await rig.Controller.UndoAsync());
    }

    [Fact]
    public async Task ProtectingACopiedValue_AppliesToLaterCopies_AndAsksForANewLook()
    {
        var rig = new Rig();
        rig.OnClipboard("홍길동");
        Assert.Equal(RestorationResult.Done, await rig.Controller.ProtectCopiedValueAsync(UserValueKind.Name));
        Assert.Equal(10u, Assert.Single(rig.Noted));
        Assert.Equal("담당 [이름1-KRTWMB]님", rig.Protect("담당 홍길동님"));
    }

    [Fact]
    public async Task AtStartup_ACopyLeftByAnEarlierRunIsRemoved_AndReported()
    {
        var rig = new Rig();
        rig.Clipboard.Outcomes.Enqueue(PrivateCopyOutcome.Cleared);
        await rig.Controller.CleanUpLeftoverAsync();
        Assert.Equal(((Guid?)null, (string?)null), Assert.Single(rig.Clipboard.Replaces));
        Assert.Equal(RestorationNotice.LeftoverRemoved, Assert.Single(rig.Notices));
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < until, "timed out");
            await Task.Delay(5);
        }
    }
}
