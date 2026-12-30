using System.IO;
using System.Text.RegularExpressions;

namespace Privon.App;

/// <summary>
/// 0.6.0 (docs/lifetime.md §7) -- removes PRIVON's own diagnostic logs older than <see cref="Age"/>. A file is removed only when its name is the one PRIVON
/// gives and its first line has the form of a PRIVON diagnostic line; anything else, a link included, is left. Failures are ignored: it is tried again at
/// the next start.
/// </summary>
internal static partial class DiagnosticLogCleanup
{
    public static readonly TimeSpan Age = TimeSpan.FromDays(7);

    [GeneratedRegex(@"^privon-diagnostic-\d{8}-\d{6}\.log$", RegexOptions.CultureInvariant)]
    private static partial Regex Name();

    // every line the recorder writes: the layer, then name=value fields
    [GeneratedRegex(@"^(app|windows|write|fg)\|[A-Za-z]+=", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    /// <summary>The logs of the current user's temporary folder, where the recorder writes.</summary>
    public static int RunForThisUser() => Run(Path.GetTempPath(), DateTime.UtcNow);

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
                    if (!StartsLikeALog(path)) continue;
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

    private static bool StartsLikeALog(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var head = new byte[64];
        int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        int start = read >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF ? 3 : 0;
        return Line().IsMatch(System.Text.Encoding.UTF8.GetString(head, start, read - start));
    }
}
