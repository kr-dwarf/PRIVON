using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Privon.Connect;

namespace Privon.App;

/// <summary>The disk, for the connector rules. A symbolic link or junction counts as a link; a cloud placeholder does not.</summary>
internal sealed class DiskWorkspaceFiles : IWorkspaceFiles
{
    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsLink(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget is not null;
    }

    public long FileLength(string path) => new FileInfo(path).Length;

    public IReadOnlyList<WorkspaceEntry> List(string directory) =>
        [.. new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })
            .Select(e => new WorkspaceEntry(e.Name, e.FullName, e is DirectoryInfo, e.LinkTarget is not null, e is FileInfo file && e.LinkTarget is null ? file.Length : 0))];

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public void WriteNewFile(string path, byte[] content)
    {
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            stream.Write(content);
            stream.Flush(flushToDisk: true);
            stream.Dispose();
        }
        catch
        {
            stream.Dispose();
            File.Delete(path);   // the file is this call's own; a part of it must not stay
            throw;
        }
    }

    public void DeleteFile(string path) => File.Delete(path);
}

/// <summary>The position records of protected copies (docs/app-connections.md §2): DPAPI for the current user, in PRIVON's own folder. A record
/// that cannot be opened is skipped, never guessed at.</summary>
internal sealed class CopyRecordStore(string directory)
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PRIVON-copy-record-v1");

    public void Save(CopyManifest manifest)
    {
        Directory.CreateDirectory(directory);
        var sealedBytes = ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(manifest), Entropy, DataProtectionScope.CurrentUser);
        var path = Path.Combine(directory, manifest.Id + ".bin");
        File.WriteAllBytes(path + ".tmp", sealedBytes);
        File.Move(path + ".tmp", path, overwrite: true);
    }

    public IReadOnlyList<CopyManifest> LoadAll()
    {
        if (!Directory.Exists(directory)) return [];
        var records = new List<CopyManifest>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.bin"))
        {
            try
            {
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
                if (JsonSerializer.Deserialize<CopyManifest>(bytes) is { Version: CopyManifest.CurrentVersion } manifest) records.Add(manifest);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
            {
            }
        }

        return records;
    }
}

/// <summary>The Claude Code user settings file (docs/app-connections.md §4). The text before a change is kept beside it.</summary>
internal sealed class ClaudeSettingsFile(string path)
{
    public const string BackupSuffix = ".privon-backup";

    public static ClaudeSettingsFile ForCurrentUser()
    {
        var folder = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        return new ClaudeSettingsFile(Path.Combine(folder, "settings.json"));
    }

    public string FilePath => path;

    public string? Read() => File.Exists(path) ? File.ReadAllText(path) : null;

    public void Write(string json)
    {
        // a settings file that is a link (dotfiles kept elsewhere) is written where it points, so the link stays
        var target = File.Exists(path) && new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true) is { } linked ? linked.FullName : path;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        if (File.Exists(target)) File.Copy(target, path + BackupSuffix, overwrite: true);
        File.WriteAllText(target + ".privon-tmp", json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(target + ".privon-tmp", target, overwrite: true);
    }
}
