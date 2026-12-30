using Privon.App;
using Privon.Windows;

namespace Privon.App.Tests;

// 0.6.0 (docs/lifetime.md §5, T-L1..T-L10) -- the reminder about originals left on the clipboard, over fakes. No value is held by it at any point.
public sealed class ResidualReminderTests
{
    private sealed class Rig
    {
        public LifetimeSettings Settings = LifetimeSettings.Default with { ReminderMinutes = 5 };
        public uint Sequence = 10;
        public bool Paused;
        public bool Sensitive = true;
        public readonly List<uint> Reads = [];
        public readonly List<ReminderKind> Due = [];
        public readonly List<(TimeSpan Wait, TaskCompletionSource Source)> Timers = [];
        public readonly ResidualReminder Reminder;
        private long _generation;

        public Rig()
        {
            Reminder = new ResidualReminder(() => Settings, () => Sequence,
                (sequence, _) => { Reads.Add(sequence); return Task.FromResult(Sensitive); },
                () => Paused, inner: null,
                delay: (wait, cancelled) =>
                {
                    var source = new TaskCompletionSource();
                    cancelled.Register(() => source.TrySetCanceled(cancelled));
                    Timers.Add((wait, source));
                    return source.Task;
                });
            Reminder.Due += (_, kind) => Due.Add(kind);
        }

        public void Copy(uint sequence = 10, bool text = true, bool excluded = false)
        {
            Sequence = sequence;
            _generation++;
            Reminder.Record(ClipboardDiagnosticEvent.AppClipboardChangeReceived(_generation, sequence, true, text));
            Reminder.OnCopy(new ClipboardChangeNotification(sequence, true, text, excluded));
        }

        public void Ends(ClipboardDiagnosticTerminalReason reason, long? generation = null) =>
            Reminder.Record(ClipboardDiagnosticEvent.AttemptTerminal(generation ?? _generation, reason));

        public async Task TimePasses()
        {
            foreach (var (_, source) in Timers.ToArray()) source.TrySetResult();
            await Reminder.Settled.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task T_L1_WithTheReminderOff_NothingIsTimedReadOrSaid()
    {
        var rig = new Rig { Settings = LifetimeSettings.Default };
        rig.Copy();
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);

        Assert.Empty(rig.Timers);
        Assert.Empty(rig.Reads);
        Assert.Empty(rig.Due);
    }

    [Theory]
    [InlineData((int)ClipboardDiagnosticTerminalReason.WriteRejected)]
    [InlineData((int)ClipboardDiagnosticTerminalReason.WriteSkippedUnreliableSequence)]
    [InlineData((int)ClipboardDiagnosticTerminalReason.DecisionPending)]
    [InlineData((int)ClipboardDiagnosticTerminalReason.DecisionTooLarge)]
    public async Task T_L9_AnOriginalConfirmedToRemainIsSaidOnce_WithoutReadingAgain(int reason)
    {
        var rig = new Rig();
        rig.Copy();
        rig.Ends((ClipboardDiagnosticTerminalReason)reason);
        Assert.Empty(rig.Due);

        await rig.TimePasses();

        Assert.Equal([ReminderKind.OriginalRemains], rig.Due);
        Assert.Empty(rig.Reads);
        Assert.Equal(TimeSpan.FromMinutes(5), rig.Timers[^1].Wait);
    }

    [Theory]
    [InlineData((int)ClipboardDiagnosticTerminalReason.Success)]
    [InlineData((int)ClipboardDiagnosticTerminalReason.NoActionRequired)]
    [InlineData((int)ClipboardDiagnosticTerminalReason.DecisionKeptOriginal)]
    public async Task T_L10_ProtectedNothingFoundOrKeptByChoice_IsNeverSaid(int reason)
    {
        var rig = new Rig { Settings = LifetimeSettings.Default with { ReminderMinutes = 2, CheckCopiesOutsideAiApps = true } };
        rig.Copy();
        rig.Ends(ClipboardDiagnosticTerminalReason.DecisionPending);
        rig.Ends((ClipboardDiagnosticTerminalReason)reason);

        await rig.TimePasses();

        Assert.Empty(rig.Due);
        Assert.Empty(rig.Reads);
    }

    [Fact]
    public async Task T_L2_ACopyMadeOutsideAiAppsIsReadOnce_AtTheTime_OnlyWhenAskedFor()
    {
        var rig = new Rig { Settings = LifetimeSettings.Default with { ReminderMinutes = 10, CheckCopiesOutsideAiApps = true } };
        rig.Copy();
        rig.Ends(ClipboardDiagnosticTerminalReason.UnauthorizedTarget);
        Assert.Empty(rig.Reads);

        await rig.TimePasses();

        Assert.Equal([10u], rig.Reads);
        Assert.Equal([ReminderKind.CopiedOutsideAiApps], rig.Due);
    }

    [Fact]
    public async Task T_L2_WithoutThatChoice_ACopyOutsideAiAppsIsNeverRead()
    {
        var rig = new Rig();
        rig.Copy();
        rig.Ends(ClipboardDiagnosticTerminalReason.UnauthorizedTarget);

        await rig.TimePasses();

        Assert.Empty(rig.Reads);
        Assert.Empty(rig.Due);
    }

    [Fact]
    public async Task T_L3_NothingPersonalIsNotSaid()
    {
        var rig = new Rig { Settings = LifetimeSettings.Default with { ReminderMinutes = 2, CheckCopiesOutsideAiApps = true }, Sensitive = false };
        rig.Copy();
        await rig.TimePasses();
        Assert.Single(rig.Reads);
        Assert.Empty(rig.Due);
    }

    [Theory]
    [InlineData(false, false)]   // files or a picture
    [InlineData(true, true)]     // marked not to be processed by monitors
    public async Task T_L6_L7_WhatIsNotTextOrIsMarkedExcluded_IsNeverRead(bool text, bool excluded)
    {
        var rig = new Rig { Settings = LifetimeSettings.Default with { ReminderMinutes = 2, CheckCopiesOutsideAiApps = true } };
        rig.Copy(text: text, excluded: excluded);
        await rig.TimePasses();
        Assert.Empty(rig.Reads);
        Assert.Empty(rig.Due);
    }

    [Fact]
    public async Task T_L4_ANewCopyCancelsWhatWasTimed()
    {
        var rig = new Rig { Settings = LifetimeSettings.Default with { ReminderMinutes = 2, CheckCopiesOutsideAiApps = true } };
        rig.Copy(10);
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);
        rig.Copy(11, text: false);

        await rig.TimePasses();

        Assert.Empty(rig.Reads);
        Assert.Empty(rig.Due);
    }

    [Fact]
    public async Task T_L4_ALateResultOfAnOlderCopyTimesNothing()
    {
        var rig = new Rig();
        rig.Copy(10);
        rig.Copy(11);
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected, generation: 1);

        await rig.TimePasses();

        Assert.Empty(rig.Due);
    }

    [Fact]
    public async Task T_L5_AChangeNoticedOnlyByItsSequenceStopsTheReminder()
    {
        var rig = new Rig();
        rig.Copy(10);
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);
        rig.Sequence = 12;   // PRIVON's own write, or a copy not yet announced

        await rig.TimePasses();

        Assert.Empty(rig.Due);
    }

    // Review MINOR 6: "once" means once for a copy, also when the same copy is checked again.
    [Fact]
    public async Task TheSameCopyIsSaidOnlyOnce()
    {
        var rig = new Rig();
        rig.Copy();
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);
        await rig.TimePasses();
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);
        await rig.TimePasses();

        Assert.Single(rig.Due);
    }

    // Review MINOR 7: a result of the attempt before, arriving between the copy and its own announcement, says nothing about the new copy.
    [Fact]
    public async Task ALateResultArrivingBeforeTheNewCopyIsAnnouncedTimesNothing()
    {
        var rig = new Rig();
        rig.Copy(10);
        rig.Sequence = 11;
        rig.Reminder.OnCopy(new ClipboardChangeNotification(11, true, true));
        rig.Ends(ClipboardDiagnosticTerminalReason.WriteRejected, generation: 1);

        await rig.TimePasses();

        Assert.Empty(rig.Due);
    }

    [Fact]
    public async Task T_L9_APauseStopsIt_AndCancelStopsIt()
    {
        var paused = new Rig();
        paused.Copy();
        paused.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);
        paused.Paused = true;
        await paused.TimePasses();
        Assert.Empty(paused.Due);

        var cancelled = new Rig();
        cancelled.Copy();
        cancelled.Ends(ClipboardDiagnosticTerminalReason.WriteRejected);
        cancelled.Reminder.Cancel();
        await cancelled.TimePasses();
        Assert.Empty(cancelled.Due);
    }
}
