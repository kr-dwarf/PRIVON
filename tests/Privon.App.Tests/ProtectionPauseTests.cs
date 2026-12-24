using Privon.App;

namespace Privon.App.Tests;

// 0.5.0 (docs/restoration.md §8).
public sealed class ProtectionPauseTests
{
    [Fact]
    public async Task APauseEndsAfterItsTime_OrWhenResumed_AndAnOlderTimerNeverEndsANewerPause()
    {
        var timers = new List<TaskCompletionSource>();
        using var pause = new ProtectionPause((duration, cancelled) =>
        {
            Assert.Equal(TimeSpan.FromMinutes(10), duration);
            var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            timers.Add(source);
            return source.Task;
        });
        var resumed = 0;
        pause.Resumed += (_, _) => Interlocked.Increment(ref resumed);

        pause.Pause();
        Assert.True(pause.IsPaused);
        pause.Resume();
        Assert.False(pause.IsPaused);
        Assert.Equal(1, resumed);

        pause.Pause();
        timers[0].SetResult();      // the first pause's timer
        await Task.Delay(50);
        Assert.True(pause.IsPaused);
        timers[1].SetResult();
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (pause.IsPaused && DateTime.UtcNow < until) await Task.Delay(5);
        Assert.False(pause.IsPaused);
        Assert.Equal(2, resumed);
    }

    [Fact]
    public void ResumeWithoutAPauseDoesNothing()
    {
        using var pause = new ProtectionPause();
        var changed = 0;
        pause.Changed += (_, _) => changed++;
        pause.Resume();
        Assert.Equal(0, changed);
    }
}
