using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection.Restoration;

namespace Privon.Connect;

public sealed record ExportOptions(bool IncludeLevel3 = false, bool IncludeInLinks = false);

public enum ExportFailure { None, CopyMissing, FolderNotAllowed, DestinationNotEmpty, TooManyFiles, WriteFailed }

public sealed record ExportResult(
    ExportFailure Failure, int FilesWritten, int Restored, int LeftLevel3, int LeftInLinks, int LeftSourceChanged, int LeftUnknown, int Skipped)
{
    public bool Succeeded => Failure == ExportFailure.None;

    /// <summary>Files of a failed export that could not be removed again. They may hold original values, so the user is told.</summary>
    public int NotRemoved { get; init; }

    public static ExportResult Failed(ExportFailure failure) => new(failure, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>Writes the AI's work on a protected copy to a folder the user chose, with the values put back (docs/app-connections.md §3). The values are
/// read again from the unchanged originals; neither memory nor disk holds them in between.</summary>
public static class ProtectedExport
{
    // any other scheme, and protocol-relative addresses in quotes, on top of the restore pattern
    private static readonly Regex OtherLinks = new(@"[a-z][a-z0-9+.\-]{1,15}://[^\s<>]*|[""'=(]//[\w\-]+\.[^\s<>""']*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly record struct Value(string Text, RiskLevel Level);

    public static ExportResult Run(IWorkspaceFiles files, CopyManifest manifest, string destination, ExportOptions options, IReadOnlyList<string> knownRoots)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(knownRoots);

        if (manifest.Version != CopyManifest.CurrentVersion || !files.DirectoryExists(manifest.CopyRoot)) return ExportResult.Failed(ExportFailure.CopyMissing);
        if (!PathRules.IsPlainLocal(files, destination) || !PathRules.IsPlainLocal(files, manifest.CopyRoot)) return ExportResult.Failed(ExportFailure.FolderNotAllowed);
        foreach (var root in knownRoots.Append(manifest.CopyRoot).Append(manifest.SourceRoot))
            if (PathRules.Overlap(files, destination, root)) return ExportResult.Failed(ExportFailure.FolderNotAllowed);
        if (files.FileExists(destination) || (files.DirectoryExists(destination) && files.List(destination).Count > 0))
            return ExportResult.Failed(ExportFailure.DestinationNotEmpty);

        var values = new Dictionary<string, Value>(StringComparer.Ordinal);
        var unavailable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in manifest.Files) ReadValues(files, manifest, file, values, unavailable);

        var pattern = ProtectedCopy.TokenPattern(manifest.Letters);
        var target = PathRules.Full(destination);
        var copy = PathRules.Full(manifest.CopyRoot);
        var written = new List<WrittenFile>();
        int restored = 0, level3 = 0, inLinks = 0, changed = 0, unknown = 0, skipped = 0, count = 0, leftPartial = 0;
        long total = 0;

        try
        {
            files.CreateDirectory(target);
            var pending = new Stack<string>();
            pending.Push(copy);
            while (pending.Count > 0)
            {
                foreach (var entry in files.List(pending.Pop()).OrderBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase))
                {
                    if (entry.IsLink || PathRules.ReachesDevice(entry.FullPath) || (entry.IsDirectory && ProtectedCopy.IsHistoryOrSettingsFolder(entry.Name))) { skipped++; continue; }
                    if (entry.IsDirectory) { pending.Push(entry.FullPath); continue; }
                    // the same limits as a copy, so what is read into memory stays bounded
                    if (++count > ProtectedCopy.MaxFiles || (total += entry.Length) > ProtectedCopy.MaxTotalBytes) return Abort(ExportFailure.TooManyFiles);

                    var bytes = files.ReadAllBytes(entry.FullPath);
                    if ((total += Math.Max(0, bytes.LongLength - entry.Length)) > ProtectedCopy.MaxTotalBytes) return Abort(ExportFailure.TooManyFiles);
                    var output = bytes;
                    if (bytes.LongLength <= TextFiles.MaxBytes && TextFiles.TryDecode(bytes, out var text, out var kind))
                    {
                        Match[] links = options.IncludeInLinks ? [] : [.. SessionVault.LinkPattern.Matches(text).Cast<Match>(), .. OtherLinks.Matches(text).Cast<Match>()];
                        int before = restored;
                        var replaced = pattern.Replace(text, match =>
                        {
                            if (!values.TryGetValue(match.Value, out var value))
                            {
                                if (unavailable.Contains(match.Value)) changed++; else unknown++;
                                return match.Value;
                            }

                            if (value.Level == RiskLevel.Level3 && !options.IncludeLevel3) { level3++; return match.Value; }
                            if (links.Any(link => match.Index < link.Index + link.Length && link.Index < match.Index + match.Length)) { inLinks++; return match.Value; }
                            restored++;
                            return value.Text;
                        });
                        if (restored != before) output = TextFiles.Encode(replaced, kind);
                    }

                    var path = Path.Combine(target, Path.GetRelativePath(copy, entry.FullPath));
                    var folder = Path.GetDirectoryName(path)!;
                    files.CreateDirectory(folder);
                    // a link put on the way after the run started would send the values somewhere else
                    if (!PathRules.IsPlainLocal(files, folder) || files.FileExists(path)) return Abort(ExportFailure.WriteFailed);
                    var owner = files.WriteNewFile(path, output);   // a failed write removes its own part; a file already there is not ours
                    written.Add(new WrittenFile(path, TextFiles.Sha256(output), owner));
                    if (!files.ReadAllBytes(path).AsSpan().SequenceEqual(output)) return Abort(ExportFailure.WriteFailed);
                }
            }
        }
        catch (PartialFileLeftException)
        {
            leftPartial = 1;
            return Abort(ExportFailure.WriteFailed);
        }
        catch (Exception)
        {
            return Abort(ExportFailure.WriteFailed);   // whatever went wrong, no half export with values is left behind
        }

        return new ExportResult(ExportFailure.None, written.Count, restored, level3, inLinks, changed, unknown, skipped);

        ExportResult Abort(ExportFailure failure)
        {
            return ExportResult.Failed(failure) with { NotRemoved = leftPartial + ProtectedCopy.Remove(files, written) };
        }
    }

    // A value is taken only from an original that is still byte for byte the file the copy was made from: a moved position could name another person's value.
    private static void ReadValues(IWorkspaceFiles files, CopyManifest manifest, ManifestFile file, Dictionary<string, Value> values, HashSet<string> unavailable)
    {
        string? text = null;
        try
        {
            var path = Path.Combine(manifest.SourceRoot, file.RelativePath);
            if (PathRules.IsSameOrInside(path, manifest.SourceRoot) && files.FileExists(path) && !files.IsLink(path) && files.FileLength(path) <= TextFiles.MaxBytes)
            {
                var bytes = files.ReadAllBytes(path);
                if (string.Equals(TextFiles.Sha256(bytes), file.Sha256, StringComparison.OrdinalIgnoreCase) && TextFiles.TryDecode(bytes, out var decoded, out _))
                    text = decoded;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            text = null;
        }

        foreach (var token in file.Tokens)
        {
            if (text is null || token.Start < 0 || token.Length <= 0 || token.Start > text.Length - token.Length)
            {
                unavailable.Add(token.Token);
                continue;
            }

            // the same value written two ways shares a token: the first one read is put back, and the stricter level is kept
            var value = new Value(text.Substring(token.Start, token.Length), token.Level);
            if (values.TryGetValue(token.Token, out var known))
                values[token.Token] = known with { Level = known.Level > value.Level ? known.Level : value.Level };
            else
                values[token.Token] = value;
        }
    }
}
