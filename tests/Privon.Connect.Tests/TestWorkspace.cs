using System.Text;
using Privon.Detection;

namespace Privon.Connect.Tests;

/// <summary>An in-memory file tree and the shared detection chain, so the connector rules run with no disk, store or registry.</summary>
internal sealed class TestWorkspace : IWorkspaceFiles
{
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _directories = new(StringComparer.OrdinalIgnoreCase) { @"C:\" };

    public HashSet<string> Links { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? CorruptOnWrite { get; set; }

    /// <summary>A write of this path stores half the content and then fails, as a full disk does.</summary>
    public string? FailOnWrite { get; set; }

    public IReadOnlyCollection<string> Files => _files.Keys;

    public static readonly SensitiveScanner Scan = Scanner(DetectionPipeline.CreateDefault());

    private static SensitiveScanner Scanner(DetectionPipeline pipeline) => text =>
        [.. CandidatePolicyEvaluator.Evaluate(ExceptionTrustedEvaluator.Evaluate(pipeline.Detect(text), [], []))
            .Where(d => d.Disposition != CandidateDisposition.Bypass)];

    public void Add(string path, string text) => AddBytes(path, Encoding.UTF8.GetBytes(text));

    public void AddBytes(string path, byte[] bytes)
    {
        CreateDirectory(Path.GetDirectoryName(path)!);
        _files[path] = bytes;
    }

    public string Text(string path) => Encoding.UTF8.GetString(_files[path]);

    public byte[] Bytes(string path) => _files[path];

    public bool FileExists(string path) => _files.ContainsKey(path);

    public bool DirectoryExists(string path) => _directories.Contains(Path.TrimEndingDirectorySeparator(path));

    public bool IsLink(string path) => Links.Contains(Path.TrimEndingDirectorySeparator(path));

    public long FileLength(string path) => _files[path].LongLength;

    public IReadOnlyList<WorkspaceEntry> List(string directory)
    {
        var parent = Path.TrimEndingDirectorySeparator(directory);
        var folders = _directories.Where(d => string.Equals(Path.GetDirectoryName(d), parent, StringComparison.OrdinalIgnoreCase))
            .Select(d => new WorkspaceEntry(Path.GetFileName(d), d, true, IsLink(d), 0));
        var files = _files.Where(f => string.Equals(Path.GetDirectoryName(f.Key), parent, StringComparison.OrdinalIgnoreCase))
            .Select(f => new WorkspaceEntry(Path.GetFileName(f.Key), f.Key, false, IsLink(f.Key), f.Value.LongLength));
        return [.. folders.Concat(files)];
    }

    public byte[] ReadAllBytes(string path) => _files.TryGetValue(path, out var bytes) ? [.. bytes] : throw new FileNotFoundException();

    public void CreateDirectory(string path)
    {
        for (var current = Path.TrimEndingDirectorySeparator(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
            _directories.Add(current);
    }

    public void WriteNewFile(string path, byte[] content)
    {
        if (_files.ContainsKey(path)) throw new IOException("exists");
        if (path.Equals(FailOnWrite, StringComparison.OrdinalIgnoreCase))
        {
            _files[path] = content[..(content.Length / 2)];
            throw new IOException("disk full");
        }

        _files[path] = path.Equals(CorruptOnWrite, StringComparison.OrdinalIgnoreCase) ? [.. content, 0x20] : [.. content];
    }

    public void DeleteFile(string path) => _files.Remove(path);
}
