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
            if (FailAndEmptyNextWrite is { } emptied)
            {
                FailAndEmptyNextWrite = null;
                Empty = true;
                EmptySequence = emptied;
                read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);
                return Task.FromResult(ClipboardWriteResult.Failure(ClipboardWriteOutcome.NativeFailure, mutated: true) with { EmptiedSequence = emptied });
            }

            if (WriteOutcome != ClipboardWriteOutcome.Success)
                return Task.FromResult(ClipboardWriteResult.Failure(WriteOutcome, mutated: false));
            Writes.Add((text, owner));
            read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(expectedSequence + 1, true, text));
            return Task.FromResult(ClipboardWriteResult.Success(expectedSequence + 1));
        }

        /// <summary>Whether the clipboard holds nothing at all; a write into it is refused otherwise.</summary>
        public bool Empty { get; set; }

        public uint EmptySequence { get; set; } = 33;

        /// <summary>The next write of each kind fails and leaves the clipboard empty at this number.</summary>
        public uint? FailAndEmptyNextWrite { get; set; }
        public uint? FailAndEmptyNextRecovery { get; set; }

        public Task<ClipboardWriteResult> WriteIfEmptyAsync(ForegroundTargetSnapshot expectedTarget, uint emptiedSequence, string text, Guid owner)
        {
            if (!Empty || emptiedSequence != EmptySequence) return Task.FromResult(ClipboardWriteResult.Failure(ClipboardWriteOutcome.SequenceChanged, mutated: false));
            if (FailAndEmptyNextRecovery is { } again)
            {
                FailAndEmptyNextRecovery = null;
                EmptySequence = again;
                return Task.FromResult(ClipboardWriteResult.Failure(ClipboardWriteOutcome.NativeFailure, mutated: false) with { EmptiedSequence = again });
            }
            Empty = false;
            return WriteAsync(expectedTarget, 20, text, owner);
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
        public readonly List<TaskCompletionSource> SlowRetries = [];
        public readonly RestorationController Controller;

        public Rig(bool listen = true)
        {
            var letters = new Queue<string>(["KRTWMB", "PLQZXC", "DFGHJK"]);
            Vault = new SessionVault(() => new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), () => letters.Dequeue());
            Clipboard = new FakePrivateClipboard(Read);
            Controller = new RestorationController(Vault, new ClipboardOperationGate(), Capture, Read, Clipboard, Noted.Add,
                (lifetime, cancelled) =>
                {
                    if (lifetime != RestorationController.CopyLifetime && lifetime != TimeSpan.FromSeconds(5)) return Task.CompletedTask;
                    var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    cancelled.Register(() => source.TrySetCanceled(cancelled));
                    (lifetime == RestorationController.CopyLifetime ? Delays : SlowRetries).Add(source);
                    return source.Task;
                }, Own);
            if (listen) Controller.Notice += (_, notice) => Notices.Add(notice);
        }

        public void OnClipboard(string text) => Read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(10, true, text));

        // A write that emptied the clipboard and could not put anything back, as the pipeline records it.
        public void FailedAndEmptied(string raw, uint emptiedSequence)
        {
            var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: Vault);
            var outcome = processor.ProcessWithAutoProtect(Capture.SnapshotToReturn, new ClipboardTextSnapshot(5, true, raw));
            outcome.WritePlan!.KeepForUndo!(emptiedSequence);
        }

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

    // 0.6.0 (docs/lifetime.md §3): a preview does not take in a text longer than what is kept.
    [Fact]
    public async Task ATextTooLongIsNotTakenIntoAPreview()
    {
        var rig = new Rig();
        rig.OnClipboard(new string('a', SessionVault.MaxUndoLength + 1));

        var (result, preview) = await rig.Controller.PreviewAsync();

        Assert.Equal(RestorationResult.TooLarge, result);
        Assert.Null(preview);
    }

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

    // Review B1: a second restore while the clipboard holds the first restored copy must never leave originals behind as the "protected" text.
    [Fact]
    public async Task RestoringAgainOverTheRestoredCopy_StillLeavesTheAnswerWithTokens()
    {
        var rig = new Rig();
        var protectedText = rig.Protect($"tel {Phone} card 4111 1111 1111 1111");
        rig.OnClipboard(protectedText);
        var (_, first) = await rig.Controller.PreviewAsync();
        Assert.Equal(RestorationResult.Done, await rig.Controller.RestoreAsync(first!, Default));
        Assert.Contains(Phone, rig.Clipboard.Writes[0].Text);

        // Same window with the Level 3 box ticked, and a window opened afresh: both work from the tokens.
        Assert.Equal(RestorationResult.Done, await rig.Controller.RestoreAsync(first!, new RestoreOptions(IncludeLevel3: true)));
        var (_, second) = await rig.Controller.PreviewAsync();
        Assert.Equal(protectedText, second!.SourceText);
        Assert.Equal(RestorationResult.Done, await rig.Controller.RestoreAsync(second, new RestoreOptions(IncludeLevel3: true)));

        rig.Vault.Clear();
        await rig.Controller.WaitForCleanupAsync();
        Assert.Equal(protectedText, Assert.Single(rig.Clipboard.Replaces).Replacement);
    }

    // Review B3: a write that fails without touching the clipboard must not lose track of the copy that is still there.
    [Fact]
    public async Task AFailedSecondWrite_KeepsTrackOfTheFirstCopy()
    {
        var rig = new Rig();
        var token = rig.Protect(Phone);
        rig.OnClipboard(token);
        var (_, preview) = await rig.Controller.PreviewAsync();
        await rig.Controller.RestoreAsync(preview!, Default);
        rig.Clipboard.WriteOutcome = ClipboardWriteOutcome.Busy;

        Assert.Equal(RestorationResult.WriteFailed, await rig.Controller.RestoreAsync(preview!, Default));
        Assert.True(rig.Controller.HoldsCopy);
        await rig.Controller.TakeBackAsync();
        Assert.Equal(rig.Clipboard.Writes[0].Owner, Assert.Single(rig.Clipboard.Replaces).Owner);
    }

    // Review B4: a clipboard busy at startup is retried and reported, also to a listener that subscribes later.
    [Fact]
    public async Task ABusyClipboardAtStartup_IsReportedToTheFirstListener_AndRetried()
    {
        var rig = new Rig(listen: false);
        for (int i = 0; i < 6; i++) rig.Clipboard.Outcomes.Enqueue(PrivateCopyOutcome.Unavailable);
        await rig.Controller.CleanUpLeftoverAsync();

        var heard = new List<RestorationNotice>();
        rig.Controller.Notice += (_, notice) => heard.Add(notice);
        Assert.Equal(RestorationNotice.CopyMayRemain, Assert.Single(heard));
        Assert.True(rig.Controller.HoldsCopy);

        rig.Clipboard.Outcomes.Enqueue(PrivateCopyOutcome.Cleared);
        Assert.Single(rig.SlowRetries).SetResult();
        await WaitUntil(() => !rig.Controller.HoldsCopy);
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

    // QA follow-up: a write and its rollback that both failed leave the clipboard empty; the kept original must still come back.
    [Fact]
    public async Task Undo_BringsTheOriginalBack_WhenAFailedWriteLeftTheClipboardEmpty()
    {
        var rig = new Rig();
        rig.FailedAndEmptied(Phone, emptiedSequence: 33);
        rig.Read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);
        rig.Clipboard.Empty = true;

        Assert.Equal(RestorationResult.Done, await rig.Controller.UndoAsync());

        Assert.Equal(Phone, Assert.Single(rig.Clipboard.Writes).Text);
    }

    [Fact]
    public async Task Undo_DoesNotWriteOverACopyThatIsNotText()
    {
        var rig = new Rig();
        rig.Protect(Phone);
        rig.Read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);
        rig.Clipboard.Empty = false;

        Assert.Equal(RestorationResult.ClipboardUnavailable, await rig.Controller.UndoAsync());

        Assert.Empty(rig.Clipboard.Writes);
    }

    // Controller decision: only the recovery of a failed write -- not a clipboard the user emptied.
    [Fact]
    public async Task Undo_AfterAnOrdinaryProtection_DoesNotRefillAClipboardThatWasEmptied()
    {
        var rig = new Rig();
        rig.Protect(Phone);
        rig.Read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);
        rig.Clipboard.Empty = true;

        Assert.Equal(RestorationResult.ClipboardUnavailable, await rig.Controller.UndoAsync());
        Assert.Empty(rig.Clipboard.Writes);
    }

    [Fact]
    public async Task Undo_AfterTheClipboardWasUsedAndEmptiedAgain_DoesNotRefillIt()
    {
        var rig = new Rig();
        rig.FailedAndEmptied(Phone, emptiedSequence: 33);
        rig.Read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);
        rig.Clipboard.Empty = true;
        rig.Clipboard.EmptySequence = 40;

        Assert.Equal(RestorationResult.ClipboardUnavailable, await rig.Controller.UndoAsync());
        Assert.Empty(rig.Clipboard.Writes);
    }

    // Final review F-1: a recovery that fails too can be tried again.
    [Fact]
    public async Task Undo_WhenTheRecoveryWriteFailsToo_CanBeTriedAgain()
    {
        var rig = new Rig();
        rig.FailedAndEmptied(Phone, emptiedSequence: 33);
        rig.Read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.FormatUnavailable);
        rig.Clipboard.Empty = true;
        rig.Clipboard.FailAndEmptyNextRecovery = 50;

        Assert.Equal(RestorationResult.ClipboardUnavailable, await rig.Controller.UndoAsync());
        Assert.Equal(RestorationResult.Done, await rig.Controller.UndoAsync());

        Assert.Equal(Phone, Assert.Single(rig.Clipboard.Writes).Text);
    }

    // Final review F-1: Undo's own write can be the one that empties the clipboard.
    [Fact]
    public async Task Undo_WhoseOwnWriteEmptiedTheClipboard_CanStillGiveTheOriginalBack()
    {
        var rig = new Rig();
        var written = rig.Protect(Phone);
        rig.OnClipboard(written);
        rig.Clipboard.FailAndEmptyNextWrite = 60;

        Assert.Equal(RestorationResult.WriteFailed, await rig.Controller.UndoAsync());
        Assert.Equal(RestorationResult.Done, await rig.Controller.UndoAsync());

        Assert.Equal(Phone, Assert.Single(rig.Clipboard.Writes).Text);
    }
}
