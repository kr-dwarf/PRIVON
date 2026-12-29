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
        public readonly ClipboardCleanupAction Action;

        public Rig()
        {
            var processor = new ClipboardPrivacyProcessor(new FakeTrustExceptionProvider(), vault: Vault);
            Action = new ClipboardCleanupAction(Read, Write, new ClipboardOperationGate(), Capture, processor, Noted.Add, _ => Task.CompletedTask);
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
        Assert.False(await rig.Action.HoldsPersonalInformationAsync(10));
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
    }

    [Fact]
    public async Task TheCheckForTheReminderReadsOnlyTheSameContent_AndWritesNothing()
    {
        var rig = new Rig();
        rig.OnClipboard("연락처 " + Phone, sequence: 10);

        Assert.True(await rig.Action.HoldsPersonalInformationAsync(10));
        Assert.False(await rig.Action.HoldsPersonalInformationAsync(9));
        Assert.Empty(rig.Write.ReceivedReplacementTexts);
        Assert.False(rig.Vault.TryGetLastProtection(out _, out _));
    }
}
