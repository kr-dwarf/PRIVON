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

    public static LifetimeSettings From(PrivonSettings stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return new(
            Offered(SessionLimitChoices, stored.SessionLimitHours) ?? Default.SessionLimitHours,
            Offered(RestoreCopyChoices, stored.RestoreCopySeconds) ?? Default.RestoreCopySeconds,
            Offered(ReminderChoices, stored.ReminderMinutes),
            stored.CheckCopiesOutsideAiApps);
    }

    public PrivonSettings ApplyTo(PrivonSettings stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return stored with
        {
            SessionLimitHours = SessionLimitHours,
            RestoreCopySeconds = RestoreCopySeconds,
            ReminderMinutes = ReminderMinutes,
            CheckCopiesOutsideAiApps = CheckCopiesOutsideAiApps,
        };
    }

    private static int? Offered(IReadOnlyList<int> choices, int? value) => value is { } chosen && choices.Contains(chosen) ? chosen : null;
}

/// <summary>Loads the choices once and keeps what was last saved, so that reading them on a timer or a clipboard notification costs no file access.</summary>
internal sealed class LifetimeSettingsService
{
    private readonly PrivonLocalStore _store;
    private volatile LifetimeSettings _current;

    public LifetimeSettingsService(PrivonLocalStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _current = LifetimeSettings.From(store.LoadSettings());
    }

    public LifetimeSettings Current => _current;

    /// <summary>Raised after a choice was saved.</summary>
    public event EventHandler? Changed;

    public void Save(LifetimeSettings chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        _store.SaveSettings(chosen.ApplyTo(_store.LoadSettings()));
        _current = LifetimeSettings.From(chosen.ApplyTo(PrivonSettings.SafeDefault));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
