using Privon.Storage;

namespace Privon.App;

/// <summary>0.6.0 (docs/lifetime.md) -- the user's choices about how long things stay. Anything that is not one of the offered choices reads as the default.</summary>
internal sealed record LifetimeSettings(int SessionLimitHours, int RestoreCopySeconds, int? ReminderMinutes, bool CheckCopiesOutsideAiApps)
{
    public static readonly IReadOnlyList<int> SessionLimitChoices = [8, 12, 24];
    public static readonly IReadOnlyList<int> RestoreCopyChoices = [30, 60, 120];
    public static readonly IReadOnlyList<int> ReminderChoices = [2, 5, 10, 30];
    /// <summary>What turning the reminder on starts with.</summary>
    public const int DefaultReminderMinutes = 5;

    public static readonly LifetimeSettings Default = new(12, 60, null, false);

    public static LifetimeSettings From(PrivonSettings stored) => throw new NotImplementedException();
    public PrivonSettings ApplyTo(PrivonSettings stored) => throw new NotImplementedException();
}
