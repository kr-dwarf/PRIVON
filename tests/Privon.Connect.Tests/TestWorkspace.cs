using System.Text;
using Privon.Detection;

namespace Privon.Connect.Tests;

/// <summary>An in-memory file tree and the shared detection chain, so the connector rules run with no disk, store or registry.</summary>
internal sealed class TestWorkspace : IWorkspaceFiles
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase) { @"C:\" };

    public HashSet<string> Links { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Something else changes this file right after it is written.</summary>
    public string? CorruptOnWrite { get; set; }

    /// <summary>A write of this path fails, as on a full disk.</summary>
    public string? FailOnWrite { get; set; }

    /// <summary>A write of this path fails and its part stays.</summary>
    public string? PartialOnWrite { get; set; }

    public IReadOnlyCollection<string> Files => _files.Keys;

    /// <summary>Runs just before a write, as another process acting between a check and the create would.</summary>
    public Action<string>? BeforeWrite { get; set; }

    /// <summary>A folder that is really somewhere else: a mapped network drive or a substituted drive (path as written, real location).</summary>
    public Dictionary<string, string> RealLocations { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A length a listing reports, so a size limit can be tried without holding that much.</summary>
    public Dictionary<string, long> ReportedLengths { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A path Windows will not tell anything about (access denied, an I/O error): the yes/no questions answer no.</summary>
    public HashSet<string> Unreadable { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Where a link points.</summary>
    public Dictionary<string, string> LinkTargets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> Opened { get; } = [];

    /// <summary>A link whose far side must not be reached, and every call that reached it. A call that follows a link (the yes/no questions)
    /// counts on the link itself too; reading the link (<see cref="State"/>, <see cref="LinkTarget"/>) does not.</summary>
    public string? Watched { get; set; }

    public List<string> PastWatched { get; } = [];

    private void Look(string path, bool follows)
    {
        if (Watched is { } link && PathRules.IsSameOrInside(path, link) && (follows || !PathRules.IsSameOrInside(link, path))) PastWatched.Add(path);
    }

    public PathState State(string path) =>
        Reached(path) && Unreadable.Contains(path) ? throw new UnauthorizedAccessException()
        : _files.ContainsKey(path) ? PathState.File
        : _directories.Contains(Path.TrimEndingDirectorySeparator(path)) ? PathState.Directory : PathState.Missing;

    private bool Reached(string path)
    {
        Look(path, follows: false);
        return true;
    }

    public string? LinkTarget(string path) => Reached(path) ? LinkTargets.GetValueOrDefault(Path.TrimEndingDirectorySeparator(path)) : null;

    public string PhysicalPath(string path)
    {
        foreach (var (written, real) in RealLocations)
        {
            if (PathRules.IsSameOrInside(path, written)) return Path.Combine(real, Path.GetRelativePath(written, path));
        }

        return path;
    }

    public static readonly SensitiveScanner Scan = Scanner(DetectionPipeline.CreateDefault());

    private static SensitiveScanner Scanner(DetectionPipeline pipeline) => text =>
        [.. CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate(pipeline.Detect(text), [], []))
            .Where(d => d.Disposition != CandidateDisposition.Bypass)];

    public void Add(string path, string text) => AddBytes(path, Encoding.UTF8.GetBytes(text));

    public void AddBytes(string path, byte[] bytes)
    {
        CreateDirectory(Path.GetDirectoryName(path)!);
        _files[path] = bytes;
        _marks[path] = ++_lastMark;   // every file put there is another file, whatever it holds
    }

    private readonly Dictionary<string, int> _marks = new(StringComparer.OrdinalIgnoreCase);
    private int _lastMark;

    /// <summary>A file system that cannot tell one file from another (FAT, exFAT).</summary>
    public bool GivesNoMarks { get; set; }

    public string Text(string path) => Encoding.UTF8.GetString(_files[path]);

    public byte[] Bytes(string path) => _files[path];

    public bool FileExists(string path)
    {
        Look(path, follows: true);
        return _files.ContainsKey(path) && !Unreadable.Contains(path);
    }

    public bool DirectoryExists(string path)
    {
        Look(path, follows: true);
        return _directories.Contains(Path.TrimEndingDirectorySeparator(path));
    }

    public bool IsLink(string path)
    {
        Look(path, follows: true);
        return Links.Contains(Path.TrimEndingDirectorySeparator(path));
    }

    public long FileLength(string path) => _files[path].LongLength;

    public IReadOnlyList<WorkspaceEntry> List(string directory)
    {
        var parent = Path.TrimEndingDirectorySeparator(directory);
        var folders = _directories.Where(d => string.Equals(Path.GetDirectoryName(d), parent, StringComparison.OrdinalIgnoreCase))
            .Select(d => new WorkspaceEntry(Path.GetFileName(d), d, true, IsLink(d), 0));
        var files = _files.Where(f => string.Equals(Path.GetDirectoryName(f.Key), parent, StringComparison.OrdinalIgnoreCase))
            .Select(f => new WorkspaceEntry(Path.GetFileName(f.Key), f.Key, false, IsLink(f.Key), ReportedLengths.GetValueOrDefault(f.Key, f.Value.LongLength)));
        return [.. folders.Concat(files)];
    }

    public byte[] ReadAllBytes(string path)
    {
        Look(path, follows: true);
        Opened.Add(path);
        return _files.TryGetValue(path, out var bytes) ? [.. bytes] : throw new FileNotFoundException();
    }

    public void CreateDirectory(string path)
    {
        for (var current = Path.TrimEndingDirectorySeparator(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            _directories.Add(current);
    }

    /// <summary>A folder taken away again, so a link can appear there later.</summary>
    public void ForgetDirectory(string path) => _directories.Remove(path);

    public string? WriteNewFile(string path, byte[] content)
    {
        BeforeWrite?.Invoke(path);
        if (_files.ContainsKey(path)) throw new IOException("exists");
        // the contract: a write that fails takes its own part with it
        if (path.Equals(FailOnWrite, StringComparison.OrdinalIgnoreCase)) throw new IOException("disk full");
        if (path.Equals(PartialOnWrite, StringComparison.OrdinalIgnoreCase))
        {
            _files[path] = content[..(content.Length / 2)];
            throw new PartialFileLeftException("disk full");
        }

        _files[path] = path.Equals(CorruptOnWrite, StringComparison.OrdinalIgnoreCase) ? [.. content, 0x20] : [.. content];
        _marks[path] = ++_lastMark;
        return GivesNoMarks ? null : _marks[path].ToString();
    }

    /// <summary>For setting a case up; the connector itself only ever removes what it wrote.</summary>
    public void DeleteFile(string path) => _files.Remove(path);

    public bool DeleteWrittenFile(WrittenFile file)
    {
        if (!_files.TryGetValue(file.Path, out var bytes)) return true;
        if (file.Owner is null || _marks.GetValueOrDefault(file.Path).ToString() != file.Owner) return false;
        if (!TextFiles.Sha256(bytes).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
        _files.Remove(file.Path);
        return true;
    }
}
