using System.IO;

namespace Privon.App;

/// <summary>
/// PRIVON 0.4.9 -- is the running executable somewhere that will not last? Running PRIVON straight from inside the ZIP extracts it under the user's temporary
/// folder, and a registration of that path would point at nothing after cleanup.
/// </summary>
internal static class ExecutableLocation
{
    internal static bool IsTemporary(string? executablePath, string temporaryDirectory)
    {
        if (string.IsNullOrEmpty(executablePath) || string.IsNullOrEmpty(temporaryDirectory)) return false;

        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(temporaryDirectory)) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(executablePath).StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    internal static bool IsCurrentProcessTemporary() => IsTemporary(Environment.ProcessPath, Path.GetTempPath());
}
