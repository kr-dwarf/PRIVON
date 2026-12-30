using Privon.App;
using Privon.Detection.Restoration;
using Privon.Windows;

namespace Privon.App.Tests;

// 0.6.0 (docs/lifetime.md §5, T-L11, T-L12) -- "replace the clipboard with the protected text", over fakes. Synthetic values only.
public sealed class ClipboardCleanupActionTests
{
    private const string Phone = "010-0000-1111";

    private sealed class Rig
    {
        public readonly SessionVault Vault = new(() => new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero), () => "KRTWMB");
        public readonly FakeForegroundTargetCapture Capture = new() { SnapshotToReturn = new(IsResolved: true, ProcessId: 4242, ProcessName: "explorer") };
        public readonly FakeClipboardReadTransport Read = new();
        public readonly FakeClipboardWriteTransport Write = new();
        public readonly List<uint> Noted = [];
        public bool Marked;
        public readonly List<Func<bool>> WantedChecks = [];
        public Action? BeforeRead;
        public uint Current;
        public readonly ClipboardCleanupAction Action;

        public Rig()
        {
            var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: Vault);
            // as the monitor does: the check is asked again inside the open clipboard, before the text is copied
            Action = new ClipboardCleanupAction(Read, Write, new ClipboardOperationGate(), Capture, processor, Noted.Add, () => Marked,
                (target, stillWanted) =>
                {
                    WantedChecks.Add(stillWanted);
                    BeforeRead?.Invoke();
                    return stillWanted() ? Read.ReadTextSnapshotAsync(target) : Task.FromResult(ClipboardTextReadResult.Failure(ClipboardReadOutcome.TargetChanged));
                },
                _ => Task.CompletedTask, () => Current);
            Write.NextResult = ClipboardWriteResult.Success(11);
        }

        public void OnClipboard(string text, uint sequence = 10) =>
            Read.NextReadResult = ClipboardTextReadResult.Success(new ClipboardTextSnapshot(sequence, true, text));
    }

    [Fact]
    public async Task T_L12_WhatWouldBeProtectedOrAskedAboutIsReplaced_AndCanBeUndone()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);

        Assert.Equal(CleanupResult.Replaced, await rig.Action.ReplaceWithProtectedAsync());

        Assert.Equal("연락처 [전화번호1-KRTWMB]", Assert.Single(rig.Write.ReceivedReplacementTexts));
        Assert.Equal(10u, Assert.Single(rig.Write.ReceivedSequences));
        Assert.Equal(11u, Assert.Single(rig.Noted));
        Assert.True(rig.Vault.TryGetLastProtection(out var original, out var written));
        Assert.Equal(("연락처 " + Phone, "연락처 [전화번호1-KRTWMB]"), (original, written));
    }

    [Fact]
    public async Task T_L12_TextWithNothingToProtectIsLeftAlone()
    {
        var rig = new Rig();
        rig.OnClipboard("회의 안건 정리");

        Assert.Equal(CleanupResult.NothingToProtect, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
        Assert.Empty(rig.Noted);
    }

    [Fact]
    public async Task T_L11_ANewCopyBetweenReadAndWriteIsKept_AndNothingIsSaidToBeDone()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        rig.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.SequenceChanged, mutated: false);

        Assert.Equal(CleanupResult.WriteFailed, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Single(rig.Write.ReceivedSequences);   // not tried again against other content
        Assert.Empty(rig.Noted);
        Assert.False(rig.Vault.TryGetLastProtection(out _, out _));
    }

    [Fact]
    public async Task TheMenuClosingBetweenReadAndWriteIsTriedAgain()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        rig.Write.ScriptWriteResults(ClipboardWriteResult.Failure(ClipboardWriteOutcome.TargetChanged, mutated: false), ClipboardWriteResult.Success(11));

        Assert.Equal(CleanupResult.Replaced, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Equal(2, rig.Write.CallCount);
    }

    [Fact]
    public async Task T_L8_AnUnreadableClipboardIsNotCalledClean()
    {
        var rig = new Rig();
        rig.Read.NextReadResult = ClipboardTextReadResult.Failure(ClipboardReadOutcome.Busy);

        Assert.Equal(CleanupResult.ClipboardUnavailable, await rig.Action.ReplaceWithProtectedAsync());
        Assert.False(await rig.Action.HoldsPersonalInformationAsync(10, () => true));
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    // Final review M-2: what was on the clipboard when the user asked is what is replaced, not what arrived while waiting to read it.
    [Fact]
    public async Task ACopyMadeBetweenTheRequestAndTheReadIsNotReplaced()
    {
        var rig = new Rig { Current = 10 };
        rig.OnClipboard("새 복사 010-0000-2222", sequence: 12);

        Assert.Equal(CleanupResult.WriteFailed, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    // Final review M-3: after PRIVON's copy is gone, "nothing was changed" is not what happened.
    [Theory]
    [InlineData((int)CleanupResult.NothingToProtect)]
    [InlineData((int)CleanupResult.ClipboardUnavailable)]
    public void AfterTheRestoredCopyIsGone_ItIsNotSaidThatNothingChanged(int result)
    {
        Assert.Equal(CleanupResult.RestoredCopyTakenBack, ClipboardCleanupAction.AfterTakeBack(heldCopy: true, stillHeld: false, (CleanupResult)result));
        Assert.Equal((CleanupResult)result, ClipboardCleanupAction.AfterTakeBack(heldCopy: true, stillHeld: true, (CleanupResult)result));
        Assert.Equal((CleanupResult)result, ClipboardCleanupAction.AfterTakeBack(heldCopy: false, stillHeld: false, (CleanupResult)result));
    }

    // Review I-1: nothing is replaced when the original could not be kept for Undo.
    [Fact]
    public async Task ATextTooLongToUndoIsNotReplaced()
    {
        var rig = new Rig();
        rig.OnClipboard(new string('a', SessionVault.MaxUndoLength) + " " + Phone);

        Assert.Equal(CleanupResult.TooLongToUndo, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    [Fact]
    public async Task AWriteThatCouldNotBeReadBackKeepsTheOriginalForUndo_AndIsNotCalledDone()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        rig.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.Busy, mutated: true);

        Assert.Equal(CleanupResult.Unconfirmed, await rig.Action.ReplaceWithProtectedAsync());

        Assert.True(rig.Vault.TryGetLastProtection(out var original, out _));
        Assert.Equal("연락처 " + Phone, original);
        Assert.Empty(rig.Noted);   // announced by the monitor like any copy
    }

    [Fact]
    public async Task ASessionThatEndsDuringTheWriteIsNotSaidToBeUndoable()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        rig.Write.OnWrite = rig.Vault.Clear;

        Assert.Equal(CleanupResult.ReplacedWithoutUndo, await rig.Action.ReplaceWithProtectedAsync());
    }

    // Review MINOR 3: a text another program marked to be left alone is not rewritten into an ordinary one.
    [Fact]
    public async Task ATextMarkedToBeLeftAloneIsNeitherReadNorReplaced()
    {
        var rig = new Rig { Marked = true };
        rig.OnClipboard("연락처 " + Phone);

        Assert.Equal(CleanupResult.MarkedToBeLeftAlone, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Equal(0, rig.Read.ReadCallCount);
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    [Fact]
    public async Task AMarkThatArrivesJustBeforeTheReadStopsTheRead()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        rig.BeforeRead = () => rig.Marked = true;

        Assert.Equal(CleanupResult.MarkedToBeLeftAlone, await rig.Action.ReplaceWithProtectedAsync());
        Assert.Equal(0, rig.Read.ReadCallCount);
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    // Review I-2: what is no longer wanted by the time the gate is free is not read.
    [Fact]
    public async Task TheCheckReadsNothingOnceItIsNoLongerWanted()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);

        Assert.False(await rig.Action.HoldsPersonalInformationAsync(10, () => false));
        Assert.Equal(0, rig.Read.ReadCallCount);
    }

    [Fact]
    public async Task TheCheckHandsTheReadACheckThatItIsStillWanted()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        bool wanted = true;

        await rig.Action.HoldsPersonalInformationAsync(10, () => wanted);

        var check = Assert.Single(rig.WantedChecks);
        wanted = false;
        Assert.False(check());   // the monitor asks this inside the open clipboard, before the text is copied
    }

    [Fact]
    public async Task TheCheckForTheReminderReadsOnlyTheSameContent_AndWritesNothing()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone, sequence: 10);

        Assert.True(await rig.Action.HoldsPersonalInformationAsync(10, () => true));
        Assert.False(await rig.Action.HoldsPersonalInformationAsync(9, () => true));
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
        Assert.False(rig.Vault.TryGetLastProtection(out _, out _));
    }

    // QA follow-up: the retry for a window that changed must not move on to a copy made after the user asked.
    [Fact]
    public async Task ACopyMadeWhileTheWriteIsTriedAgainIsNotReplaced()
    {
        var rig = new Rig();
        rig.Read.ScriptReadResults(
            ClipboardTextReadResult.Success(new ClipboardTextSnapshot(10, true, "연락처 " + Phone)),
            ClipboardTextReadResult.Success(new ClipboardTextSnapshot(12, true, "새 복사 010-0000-2222")));
        rig.Write.ScriptWriteResults(ClipboardWriteResult.Failure(ClipboardWriteOutcome.TargetChanged, mutated: false), ClipboardWriteResult.Success(13));

        Assert.Equal(CleanupResult.WriteFailed, await rig.Action.ReplaceWithProtectedAsync());

        Assert.Equal(1, rig.Write.CallCount);
        Assert.Empty(rig.Noted);
        Assert.False(rig.Vault.TryGetLastProtection(out _, out _));
    }

    [Fact]
    public async Task AWriteThatLeftTheClipboardEmptyIsRememberedAsSuch()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone);
        rig.Write.NextResult = ClipboardWriteResult.Failure(ClipboardWriteOutcome.NativeFailure, mutated: true) with { EmptiedSequence = 55 };

        Assert.Equal(CleanupResult.Unconfirmed, await rig.Action.ReplaceWithProtectedAsync());

        Assert.True(rig.Vault.TryGetLastProtection(out _, out _, out var emptied));
        Assert.Equal(55u, emptied);
    }

    // Final review: what was asked about is what is replaced, up to the read; an unknown number is not taken as unchanged.
    [Fact]
    public async Task TheReplacementIsOfTheContentTheCallerNamed()
    {
        var rig = new Rig { Current = 12 };
        rig.OnClipboard("새 복사 010-0000-2222", sequence: 12);

        Assert.Equal(CleanupResult.WriteFailed, await rig.Action.ReplaceWithProtectedAsync(asked: 10));
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    [Theory]
    [InlineData(10u, 10u, true)]
    [InlineData(10u, 12u, false)]
    [InlineData(0u, 0u, false)]
    public void StillAsked(uint asked, uint current, bool expected) =>
        Assert.Equal(expected, ClipboardCleanupAction.StillAsked(asked, current));
}
