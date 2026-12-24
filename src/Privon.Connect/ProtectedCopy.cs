using System.Text.RegularExpressions;
using Privon.Core;
using Privon.Detection;

namespace Privon.Connect;

/// <summary>One placeholder of a copy and where its value is in the original file. It holds positions, never the value.</summary>
public sealed record ManifestToken(string Token, int Start, int Length, PiiType Type, RiskLevel Level);

public sealed record ManifestFile(string RelativePath, string Sha256, IReadOnlyList<ManifestToken> Tokens);

/// <summary>The position record of a protected copy (docs/app-connections.md §2). Kept by the app, outside the copy, with no original value in it.</summary>
public sealed record CopyManifest(int Version, string Id, string SourceRoot, string CopyRoot, string Letters, IReadOnlyList<ManifestFile> Files)
{
    public const int CurrentVersion = 1;
}

public enum SkipReason { NotText, TooLarge, Link, SensitiveName, HistoryOrSettingsFolder }

public enum CopyFailure { None, SourceMissing, FolderNotAllowed, DestinationNotEmpty, TooManyFiles, WriteFailed, ScanFailed }

public sealed record CopyResult(CopyFailure Failure, CopyManifest? Manifest, int FilesCopied, int ValuesReplaced, IReadOnlyDictionary<SkipReason, int> Skipped)
{
    public bool Succeeded => Failure == CopyFailure.None;
}

public static class ProtectedCopy
{
    public const int MaxFiles = 5000;
    public const long MaxTotalBytes = 200L * 1024 * 1024;

    private static readonly string[] HistoryAndSettings = [".git", ".claude"];

    public static bool IsHistoryOrSettingsFolder(string name) => HistoryAndSettings.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>The placeholders of a copy look like the session's: [label number-six letters].</summary>
    public static Regex TokenPattern(string letters) => new(@"\[[^\[\]\r\n]{1,24}?\d{1,5}-" + Regex.Escape(letters) + @"\]", RegexOptions.CultureInvariant);

    public static CopyResult Create(
        IWorkspaceFiles files, string source, string destination, SensitiveScanner scan, ReplacementLanguage language, string letters, string id,
        IReadOnlyList<string>? knownRoots = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentException.ThrowIfNullOrEmpty(letters);
        ArgumentException.ThrowIfNullOrEmpty(id);

        var skipped = new Dictionary<SkipReason, int>();
        CopyResult Fail(CopyFailure failure) => new(failure, null, 0, 0, skipped);

        if (!PathRules.IsPlainLocal(files, source) || !PathRules.IsPlainLocal(files, destination)) return Fail(CopyFailure.FolderNotAllowed);
        if (!files.DirectoryExists(source)) return Fail(CopyFailure.SourceMissing);
        if (PathRules.Overlap(source, destination) || (knownRoots ?? []).Any(root => PathRules.Overlap(destination, root))) return Fail(CopyFailure.FolderNotAllowed);
        if (files.FileExists(destination) || (files.DirectoryExists(destination) && files.List(destination).Count > 0)) return Fail(CopyFailure.DestinationNotEmpty);

        var sourceRoot = PathRules.Full(source);
        var copyRoot = PathRules.Full(destination);
        var written = new List<string>();
        var manifestFiles = new List<ManifestFile>();
        var aliases = AliasMap.ForCopy(language, letters);
        int values = 0;
        long total = 0;

        void Skip(SkipReason reason) => skipped[reason] = skipped.GetValueOrDefault(reason) + 1;

        // Names are checked with the separators a detector expects between words; a folder or file whose name holds a value is left out whole.
        bool NameIsSensitive(string name) => scan(name).Count > 0 || scan(Path.GetFileNameWithoutExtension(name)).Count > 0;

        try
        {
            var pending = new Stack<string>();
            pending.Push(sourceRoot);
            var chosen = new List<WorkspaceEntry>();
            while (pending.Count > 0)
            {
                foreach (var entry in files.List(pending.Pop()))
                {
                    if (entry.IsLink) { Skip(SkipReason.Link); continue; }
                    if (entry.IsDirectory && IsHistoryOrSettingsFolder(entry.Name)) { Skip(SkipReason.HistoryOrSettingsFolder); continue; }
                    if (NameIsSensitive(entry.Name)) { Skip(SkipReason.SensitiveName); continue; }
                    if (entry.IsDirectory) { pending.Push(entry.FullPath); continue; }
                    if (entry.Length > TextFiles.MaxBytes) { Skip(SkipReason.TooLarge); continue; }
                    total += entry.Length;
                    chosen.Add(entry);
                    if (chosen.Count > MaxFiles || total > MaxTotalBytes) return Fail(CopyFailure.TooManyFiles);
                }
            }

            files.CreateDirectory(copyRoot);
            foreach (var entry in chosen.OrderBy(e => e.FullPath, StringComparer.OrdinalIgnoreCase))
            {
                var bytes = files.ReadAllBytes(entry.FullPath);
                if (bytes.LongLength > TextFiles.MaxBytes) { Skip(SkipReason.TooLarge); continue; }
                if (!TextFiles.TryDecode(bytes, out var text, out var kind)) { Skip(SkipReason.NotText); continue; }

                var found = scan(text);
                // A value that must be protected but cannot be named would otherwise stay in the copy (the clipboard path ends such an attempt too).
                if (found.Any(d => d.Candidate.Candidate.Canonical is null)) return Abort(CopyFailure.ScanFailed);
                var decisions = found.Select(d => d with { Disposition = CandidateDisposition.Protect }).ToList();

                var assignments = AliasAssigner.Assign(decisions, aliases);
                var replaced = AliasReplacer.Apply(text, assignments, language);
                var tokens = assignments
                    .Where(a => a.Alias is not null)
                    .Select(a => new ManifestToken(
                        a.Alias!.Value.Value, a.Decision.Candidate.Candidate.Span.Start, a.Decision.Candidate.Candidate.Span.Length,
                        a.Alias.Value.PiiType, a.Decision.Candidate.Candidate.RiskLevel))
                    .OrderBy(t => t.Start)
                    .ToList();

                var relative = Path.GetRelativePath(sourceRoot, entry.FullPath);
                var target = Path.Combine(copyRoot, relative);
                var output = tokens.Count == 0 ? bytes : TextFiles.Encode(replaced, kind);
                files.CreateDirectory(Path.GetDirectoryName(target)!);
                files.WriteNewFile(target, output);
                written.Add(target);
                if (!files.ReadAllBytes(target).AsSpan().SequenceEqual(output)) return Abort(CopyFailure.WriteFailed);

                values += tokens.Count;
                if (tokens.Count > 0) manifestFiles.Add(new ManifestFile(relative, TextFiles.Sha256(bytes), tokens));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Abort(CopyFailure.WriteFailed);
        }
        catch (Exception)
        {
            return Abort(CopyFailure.ScanFailed);
        }

        var manifest = new CopyManifest(CopyManifest.CurrentVersion, id, sourceRoot, copyRoot, letters, manifestFiles);
        return new CopyResult(CopyFailure.None, manifest, written.Count, values, skipped);

        // A copy that did not finish is not left looking like one: its files are removed.
        CopyResult Abort(CopyFailure failure)
        {
            foreach (var path in written)
            {
                try { files.DeleteFile(path); }
                catch (Exception) { /* reported as failed either way */ }
            }

            return Fail(failure);
        }
    }
}
