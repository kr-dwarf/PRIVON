using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

// 0.5.0 (docs/restoration.md §6) -- PRIVON's copies of original values. Fake natives only: no real clipboard. Synthetic text only.
public sealed class PrivateClipboardCopyTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly ForegroundTargetSnapshot Target = new(IsResolved: true, ProcessId: 4242, ProcessName: "ChatGPT");

    private static (ClipboardChangeMonitor Monitor, FakeClipboardMonitorNative Native, FakeClipboardTextNative Text) Start()
    {
        // The production precondition of a write: text is on the clipboard (it was just read), and the read-back finds the format.
        var native = new FakeClipboardMonitorNative { UnicodeTextAvailable = true, SequenceNumber = 10 };
        var text = new FakeClipboardTextNative();
        text.SetUnicodeTextPayload("ORIGINAL-CLIPBOARD-TEXT");
        var foreground = new FakeForegroundTargetSource();   // reports the same process as Target
        var monitor = new ClipboardChangeMonitor(native, textNative: text, foregroundSource: foreground);
        monitor.Start();
        return (monitor, native, text);
    }

    [Fact]
    public async Task APrivateWrite_CarriesTheExclusionFormats_AndTheMark()
    {
        var (monitor, _, text) = Start();
        var owner = Guid.NewGuid();

        var result = await monitor.WritePrivateTextIfSequenceMatchesAsync(Target, 10, "synthetic original", owner).WaitAsync(Wait);
        monitor.Stop();

        Assert.Equal(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.Equal(new byte[4], text.FormatData("CanIncludeInClipboardHistory"));
        Assert.Equal(new byte[4], text.FormatData("CanUploadToCloudClipboard"));
        Assert.NotNull(text.FormatData("ExcludeClipboardContentFromMonitorProcessing"));
        Assert.Equal(owner.ToByteArray(), text.FormatData("PRIVON.PrivateCopy"));
    }

    [Fact]
    public async Task APrivateWriteThatCannotBeExcluded_LeavesNoMarkAndPutsTheOldTextBack()
    {
        var (monitor, _, text) = Start();
        text.SetUnicodeTextPayload("previous");
        text.FailSetForFormat = "CanIncludeInClipboardHistory";

        var result = await monitor.WritePrivateTextIfSequenceMatchesAsync(Target, 10, "synthetic original", Guid.NewGuid()).WaitAsync(Wait);
        monitor.Stop();

        Assert.NotEqual(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.Null(text.FormatData("PRIVON.PrivateCopy"));
        Assert.Equal("previous", text.CurrentText);
    }

    // Review B3: putting a marked copy back after a failed write would restore originals without the mark: the clipboard is left empty instead.
    [Fact]
    public async Task AFailedWriteOverAPrivateCopy_DoesNotBringTheCopyBackUnmarked()
    {
        var (monitor, _, text) = Start();
        await monitor.WritePrivateTextIfSequenceMatchesAsync(Target, 10, "synthetic original", Guid.NewGuid()).WaitAsync(Wait);
        text.QueueSetClipboardDataResults((false, 5));

        var result = await monitor.WriteTextIfSequenceMatchesAsync(Target, 10, "protected").WaitAsync(Wait);
        monitor.Stop();

        Assert.NotEqual(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.True(result.ClipboardMutated);
        Assert.Null(text.CurrentText);
    }

    // 0.6.0: an original whose write and rollback both failed goes back only into a clipboard that holds nothing.
    [Fact]
    public async Task AWriteIntoAnEmptyClipboard_PlacesThePrivateCopy()
    {
        var (monitor, _, text) = Start();
        text.EmptyByAnotherProgram();
        var owner = Guid.NewGuid();

        var result = await monitor.WritePrivateTextIfEmptyAsync(Target, 10, "synthetic original", owner).WaitAsync(Wait);
        monitor.Stop();

        Assert.Equal(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.Equal("synthetic original", text.CurrentText);
        Assert.Equal(owner.ToByteArray(), text.FormatData("PRIVON.PrivateCopy"));
        Assert.Equal(new byte[4], text.FormatData("CanIncludeInClipboardHistory"));
    }

    [Fact]
    public async Task AWriteIntoAnEmptyClipboard_RefusesOneThatHoldsAnything()
    {
        var (monitor, _, text) = Start();

        var result = await monitor.WritePrivateTextIfEmptyAsync(Target, 10, "synthetic original", Guid.NewGuid()).WaitAsync(Wait);
        monitor.Stop();

        Assert.NotEqual(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.Equal("ORIGINAL-CLIPBOARD-TEXT", text.CurrentText);
        Assert.DoesNotContain("EmptyClipboard", text.CallLog);
    }

    [Fact]
    public async Task AWriteIntoAnEmptyClipboardThatFails_LeavesItEmpty()
    {
        var (monitor, _, text) = Start();
        text.EmptyByAnotherProgram();
        text.QueueSetClipboardDataResults((false, 5));

        var result = await monitor.WritePrivateTextIfEmptyAsync(Target, 10, "synthetic original", Guid.NewGuid()).WaitAsync(Wait);
        monitor.Stop();

        Assert.NotEqual(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.False(result.ClipboardMutated);
        Assert.Null(text.CurrentText);
        Assert.Null(text.FormatData("PRIVON.PrivateCopy"));
        Assert.Equal(10u, result.EmptiedSequence);
    }

    [Fact]
    public async Task OnlyACopyStillCarryingTheMarkIsReplaced()
    {
        var (monitor, _, text) = Start();
        var owner = Guid.NewGuid();
        await monitor.WritePrivateTextIfSequenceMatchesAsync(Target, 10, "synthetic original", owner).WaitAsync(Wait);

        Assert.Equal(PrivateCopyOutcome.NotOwned, await monitor.ReplacePrivateCopyAsync(Guid.NewGuid(), "protected").WaitAsync(Wait));
        Assert.Equal("synthetic original", text.CurrentText);
        Assert.Equal(PrivateCopyOutcome.Replaced, await monitor.ReplacePrivateCopyAsync(owner, "protected").WaitAsync(Wait));
        Assert.Equal("protected", text.CurrentText);
        Assert.Null(text.FormatData("PRIVON.PrivateCopy"));
        Assert.Equal(PrivateCopyOutcome.NotOwned, await monitor.ReplacePrivateCopyAsync(owner, null).WaitAsync(Wait));
        monitor.Stop();
    }

    [Fact]
    public async Task WithNoReplacement_ThePrivateCopyIsEmptied_AndAnyOwnerCanBeAskedFor()
    {
        var (monitor, _, text) = Start();
        await monitor.WritePrivateTextIfSequenceMatchesAsync(Target, 10, "synthetic original", Guid.NewGuid()).WaitAsync(Wait);

        Assert.Equal(PrivateCopyOutcome.Cleared, await monitor.ReplacePrivateCopyAsync(owner: null, replacementText: null).WaitAsync(Wait));
        monitor.Stop();
        Assert.Null(text.CurrentText);
    }

    [Fact]
    public async Task ABusyClipboard_IsReportedSoTheUserCanBeTold()
    {
        var (monitor, _, text) = Start();
        var owner = Guid.NewGuid();
        await monitor.WritePrivateTextIfSequenceMatchesAsync(Target, 10, "synthetic original", owner).WaitAsync(Wait);
        text.OpenClipboardResult = false;

        Assert.Equal(PrivateCopyOutcome.Unavailable, await monitor.ReplacePrivateCopyAsync(owner, "protected").WaitAsync(Wait));
        monitor.Stop();
    }

    // 0.6.0: the recovery write is only for the empty clipboard that failed write left -- not for one emptied later.
    [Fact]
    public async Task AWriteIntoAnEmptyClipboard_RefusesOneEmptiedSinceTheFailure()
    {
        var (monitor, native, text) = Start();
        text.EmptyByAnotherProgram();
        native.SequenceNumber = 12;

        var result = await monitor.WritePrivateTextIfEmptyAsync(Target, 10, "synthetic original", Guid.NewGuid()).WaitAsync(Wait);
        monitor.Stop();

        Assert.NotEqual(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.Null(text.CurrentText);
    }

    [Fact]
    public async Task AWriteWhoseOldTextCouldNotBePutBack_SaysTheClipboardWasLeftEmpty()
    {
        var (monitor, _, text) = Start();
        text.QueueSetClipboardDataResults((false, 5), (false, 5));

        var result = await monitor.WriteTextIfSequenceMatchesAsync(Target, 10, "protected").WaitAsync(Wait);
        monitor.Stop();

        Assert.True(result.ClipboardMutated);
        Assert.Null(text.CurrentText);
        Assert.Equal(10u, result.EmptiedSequence);
    }

    [Fact]
    public async Task AWriteWhoseOldTextWasPutBack_DoesNotSaySo()
    {
        var (monitor, _, text) = Start();
        text.QueueSetClipboardDataResults((false, 5), (true, 0));

        var result = await monitor.WriteTextIfSequenceMatchesAsync(Target, 10, "protected").WaitAsync(Wait);
        monitor.Stop();

        Assert.NotEqual(ClipboardWriteOutcome.Success, result.Outcome);
        Assert.Null(result.EmptiedSequence);
    }
}
