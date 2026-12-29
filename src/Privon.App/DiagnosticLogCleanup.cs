using System.IO;
using System.Text.RegularExpressions;

namespace Privon.App;

/// <summary>
/// 0.6.0 (docs/lifetime.md §7) -- removes PRIVON's own diagnostic logs older than <see cref="Age"/>. A file is removed only when its name is the one PRIVON
/// gives and its first line is PRIVON's header; anything else, a link included, is left. Failures are ignored: it is tried again at the next start.
/// </summary>
internal static partial class DiagnosticLogCleanup
{
    public static readonly TimeSpan Age = TimeSpan.FromDays(7);

    [GeneratedRegex(@"^privon-diagnostic-\d{8}-\d{6}\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    public static int Run(string directory, DateTime utcNow)
    {
        int removed = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "privon-diagnostic-*.log"))
            {
                try
                {
                    var file = new FileInfo(path);
                    if (!Name().IsMatch(file.Name) || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || utcNow - file.LastWriteTimeUtc < Age) continue;
                    if (!StartsWithHeader(path)) continue;
                    file.Delete();
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }

        return removed;
    }

    private static bool StartsWithHeader(string path)
    {
        var expected = System.Text.Encoding.UTF8.GetBytes(FileClipboardDiagnosticRecorder.Header);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var actual = new byte[expected.Length];
        return stream.ReadAtLeast(actual, actual.Length, throwOnEndOfStream: false) == actual.Length && actual.AsSpan().SequenceEqual(expected);
    }
}
