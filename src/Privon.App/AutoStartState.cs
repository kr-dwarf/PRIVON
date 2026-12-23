namespace Privon.App;

/// <summary>PRIVON 0.4.9 -- what the Windows "PRIVON" Run value says about this copy.</summary>
internal enum AutoStartState
{
    /// <summary>No registration.</summary>
    Off,

    /// <summary>Registered for this executable.</summary>
    Here,

    /// <summary>A PRIVON registration for another copy that still exists (for example the previous version's folder).</summary>
    OtherCopy,

    /// <summary>A PRIVON registration whose file no longer exists (moved or deleted folder): nothing starts at sign-in.</summary>
    Stale,

    /// <summary>A value under PRIVON's name that PRIVON did not write (or that cannot be read). It is never changed or removed.</summary>
    Foreign,

    /// <summary>Not registered for this executable, and this executable is in a temporary folder, so it is not registered.</summary>
    TemporaryLocation,
}
