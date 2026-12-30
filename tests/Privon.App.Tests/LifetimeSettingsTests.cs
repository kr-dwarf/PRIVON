using Privon.App;
using Privon.Storage;

namespace Privon.App.Tests;

// 0.6.0 (docs/lifetime.md §2, §5) -- the lifetime choices as stored. No store is opened: only the record is mapped.
public sealed class LifetimeSettingsTests
{
    [Fact]
    public void ARecordWrittenBefore060MeansTheDefaults()
    {
        Assert.Equal(new LifetimeSettings(12, 60, null, false), LifetimeSettings.From(PrivonSettings.SafeDefault));
    }

    [Theory]
    [InlineData(1000, 3600, 1)]
    [InlineData(0, -1, 0)]
    public void AValueThatIsNotOfferedReadsAsTheDefault(int hours, int seconds, int minutes)
    {
        var stored = PrivonSettings.SafeDefault with { SessionLimitHours = hours, RestoreCopySeconds = seconds, ReminderMinutes = minutes, CheckCopiesOutsideAiApps = true };

        var read = LifetimeSettings.From(stored);

        Assert.Equal((12, 60, (int?)null), (read.SessionLimitHours, read.RestoreCopySeconds, read.ReminderMinutes));
    }

    [Fact]
    public void TheChoicesAreStoredBesideTheOtherSettings()
    {
        var stored = PrivonSettings.SafeDefault with { UiLanguage = "ko" };
        var chosen = new LifetimeSettings(24, 30, 10, true);

        var written = chosen.ApplyTo(stored);

        Assert.Equal("ko", written.UiLanguage);
        Assert.Equal(chosen, LifetimeSettings.From(written));
    }
}
