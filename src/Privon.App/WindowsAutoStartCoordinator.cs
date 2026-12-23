using System.IO;

namespace Privon.App;

/// <summary>
/// Phase 0.2I -- the auto-start POLICY layer: owns the literal Run-value name ("PRIVON") and the
/// exact expected command line (the current process's own executable path, quoted), and answers
/// exactly three questions -- <see cref="IsEnabled"/>/<see cref="TryEnable"/>/<see cref="TryDisable"/>
/// -- against an injected <see cref="IWindowsAutoStartRegistration"/> seam. This type, not
/// <see cref="Privon.Windows.WindowsAutoStartManager"/>, is where the 0.1/0.2 product decision "what
/// string means PRIVON's own auto-start entry" actually lives -- exactly mirroring how
/// <c>TargetGate</c> is the only place the literal "ChatGPT" comparison lives while
/// <c>Privon.Windows</c> stays generic.
///
/// DEFAULT_OFF (Phase 0.2I AUTO-START CONTRACT, frozen): this type never writes a registration on
/// its own -- <see cref="TryEnable"/> is only ever called in direct, synchronous response to an
/// explicit user action (the tray toggle click); merely constructing this type, or calling
/// <see cref="IsEnabled"/> to query current state, performs a READ-ONLY registry lookup and can
/// never itself create, modify, or remove any registration.
///
/// PATH_MATCH (Phase 0.2I STALE/DIFFERENT PATH requirement; PRIVON 0.4.9 ownership): only a value
/// that is exactly this executable's quoted command line (Windows paths ignore case) is ON. A
/// different or missing path is never reported ON. PRIVON 0.4.9 also distinguishes who wrote the
/// value (<see cref="GetState"/>): a quoted, rooted path to a file named like PRIVON's own
/// executable is PRIVON's (another copy, or a stale one) and the user's explicit click may move it
/// here; anything else is not PRIVON's and is never overwritten or deleted. An executable in the
/// temporary folder is never registered.
///
/// FAIL_CLOSED_ON_UNRESOLVABLE_PATH: if this process's own executable path cannot be resolved (the
/// injected path provider returns null/empty -- see <see cref="_currentExecutablePathProvider"/>'s
/// own doc), <see cref="IsEnabled"/> reports <see langword="false"/> and <see cref="TryEnable"/>
/// reports failure without ever calling the registration seam at all -- this type never writes a
/// malformed/unquoted/garbage command line.
/// </summary>
internal sealed class WindowsAutoStartCoordinator
{
    /// <summary>The one literal Run-value name this whole codebase ever uses for its own
    /// registration -- see this type's own class doc for why this literal lives here and not in
    /// <see cref="Privon.Windows.WindowsAutoStartManager"/>.</summary>
    internal const string ValueName = "PRIVON";

    /// <summary>The released executable's file name (the release script renames the build output to this).</summary>
    internal const string ProductExecutableName = "PRIVON.exe";

    private readonly IWindowsAutoStartRegistration _registration;
    private readonly Func<string?> _currentExecutablePathProvider;

    private readonly Func<string, bool> _fileExists;
    private readonly Func<string> _temporaryDirectoryProvider;

    public WindowsAutoStartCoordinator(IWindowsAutoStartRegistration registration)
        : this(registration, () => Environment.ProcessPath)
    {
    }

    /// <summary>Test-only: overrides how this type resolves "the current executable's own path" --
    /// production always uses <see cref="Environment.ProcessPath"/> (the real running process's
    /// own main module path), never a hardcoded/build-configuration-specific path, so a Debug build
    /// can never accidentally register a Debug path as a Release auto-start entry or vice versa.
    /// </summary>
    internal WindowsAutoStartCoordinator(
        IWindowsAutoStartRegistration registration,
        Func<string?> currentExecutablePathProvider,
        Func<string, bool>? fileExists = null,
        Func<string>? temporaryDirectoryProvider = null)
    {
        ArgumentNullException.ThrowIfNull(registration);
        ArgumentNullException.ThrowIfNull(currentExecutablePathProvider);
        _registration = registration;
        _currentExecutablePathProvider = currentExecutablePathProvider;
        _fileExists = fileExists ?? File.Exists;
        _temporaryDirectoryProvider = temporaryDirectoryProvider ?? Path.GetTempPath;
    }

    /// <summary>True only when the PRIVON registration is exactly this executable's.</summary>
    public bool IsEnabled() => GetState() == AutoStartState.Here;

    /// <summary>PRIVON 0.4.9 -- read-only classification of the registration; never writes.</summary>
    public AutoStartState GetState()
    {
        var path = _currentExecutablePathProvider();
        if (string.IsNullOrEmpty(path)) return AutoStartState.Off;

        var temporary = ExecutableLocation.IsTemporary(path, _temporaryDirectoryProvider());
        var state = ClassifyRegistration(path);
        return temporary && state is AutoStartState.Off or AutoStartState.OtherCopy or AutoStartState.Stale
            ? AutoStartState.TemporaryLocation
            : state;
    }

    private AutoStartState ClassifyRegistration(string executablePath)
    {
        if (_registration.HasUnreadableValue(ValueName)) return AutoStartState.Foreign;
        if (!_registration.TryGetValue(ValueName, out var stored) || stored is null) return AutoStartState.Off;

        if (string.Equals(stored, $"\"{executablePath}\"", StringComparison.OrdinalIgnoreCase)) return AutoStartState.Here;

        // PRIVON writes exactly one quoted, rooted path and nothing else.
        if (stored.Length < 3 || stored[0] != '"' || stored[^1] != '"') return AutoStartState.Foreign;
        var registered = stored[1..^1];
        if (registered.Contains('"') || !Path.IsPathFullyQualified(registered)) return AutoStartState.Foreign;

        var name = Path.GetFileName(registered);
        bool named = string.Equals(name, ProductExecutableName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, Path.GetFileName(executablePath), StringComparison.OrdinalIgnoreCase);
        if (!named) return AutoStartState.Foreign;

        return _fileExists(registered) ? AutoStartState.OtherCopy : AutoStartState.Stale;
    }

    /// <summary>Writes this executable's quoted command line, on the user's explicit action only. Refused (false, never a throw) when the path cannot be
    /// resolved or is temporary, or when the value under PRIVON's name is not PRIVON's.</summary>
    public bool TryEnable()
    {
        var expected = BuildExpectedCommandLine();
        if (expected is null || GetState() is AutoStartState.Foreign or AutoStartState.TemporaryLocation) return false;

        return _registration.TrySetValue(ValueName, expected);
    }

    /// <summary>Removes the PRIVON Run value, unless it is not PRIVON's. Returns <see langword="false"/> -- never throws -- on failure; an already-absent
    /// registration is a successful outcome.</summary>
    public bool TryDisable() => GetState() != AutoStartState.Foreign && _registration.TryDeleteValue(ValueName);

    // PATH_QUOTING (Phase 0.2I EXECUTABLE PATH SAFETY): unconditionally wraps the resolved path in
    // double quotes -- safe and correct whether or not the path itself contains spaces, and matches
    // the Windows Run-value convention exactly (e.g. "C:\Program Files\PRIVON\PRIVON.exe").
    private string? BuildExpectedCommandLine()
    {
        var path = _currentExecutablePathProvider();
        return string.IsNullOrEmpty(path) ? null : $"\"{path}\"";
    }
}
