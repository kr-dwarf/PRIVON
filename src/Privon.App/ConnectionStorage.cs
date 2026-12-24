using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Privon.Connect;

namespace Privon.App;

/// <summary>The disk, for the connector rules. A symbolic link or junction counts as a link; a cloud placeholder does not.</summary>
internal sealed class DiskWorkspaceFiles : IWorkspaceFiles
{
    // which file each write created, so that another one put at the same path later is not taken for it
    private readonly ConcurrentDictionary<string, DiskHandles.FileIdentity> _created = new(StringComparer.OrdinalIgnoreCase);
    private const int MaxRemembered = 20_000;   // four of the largest runs; past it the content alone is compared
    private const int MaxHeldInARow = 20;
    private int _heldInARow;                    // when file after file is held, waiting for each would take minutes


    public bool FileExists(string path) => File.Exists(path);

    public bool DirectoryExists(string path) => Directory.Exists(path);

    public bool IsLink(string path)
    {
        FileSystemInfo info = Directory.Exists(path) ? new DirectoryInfo(path) : new FileInfo(path);
        return info.LinkTarget is not null;
    }

    public PathState State(string path)
    {
        try
        {
            return (File.GetAttributes(path) & FileAttributes.Directory) != 0 ? PathState.Directory : PathState.File;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException or ArgumentException or NotSupportedException or PathTooLongException)
        {
            return PathState.Missing;
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 123 or 161 or 267)   // a name Windows never accepts
        {
            return PathState.Missing;
        }
    }

    // the attributes and the target are read from the link itself: nothing here follows it
    public string? LinkTarget(string path)
    {
        if (State(path) == PathState.Missing) return null;
        var attributes = File.GetAttributes(path);
        if ((attributes & FileAttributes.ReparsePoint) == 0) return null;
        return (attributes & FileAttributes.Directory) != 0 ? new DirectoryInfo(path).LinkTarget : new FileInfo(path).LinkTarget;
    }

    public long FileLength(string path) => new FileInfo(path).Length;

    public IReadOnlyList<WorkspaceEntry> List(string directory) =>
        [.. new DirectoryInfo(directory).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })
            .Select(e => new WorkspaceEntry(e.Name, e.FullName, e is DirectoryInfo, e.LinkTarget is not null, e is FileInfo file && e.LinkTarget is null ? file.Length : 0))];

    public byte[] ReadAllBytes(string path) => File.ReadAllBytes(path);

    public void CreateDirectory(string path) => Directory.CreateDirectory(path);

    public string PhysicalPath(string path) => DiskHandles.PhysicalPath(path);

    public void WriteNewFile(string path, byte[] content)
    {
        var handle = DiskHandles.CreateNew(path);
        using var stream = new FileStream(handle, FileAccess.ReadWrite);
        try
        {
            // the file must be where the path says: a folder swapped for a link would put it (and the values in it) somewhere else
            var folder = DiskHandles.PhysicalPath(Path.GetDirectoryName(path)!);
            if (!DiskHandles.FinalPath(handle).Equals(Path.Combine(folder, Path.GetFileName(path)), StringComparison.OrdinalIgnoreCase)
                || !PathRules.IsPlainLocal(this, Path.GetDirectoryName(path)!))
                throw new IOException("The file would not be created where it was asked for.");
            stream.Write(content);
            stream.Flush(flushToDisk: true);
            stream.Position = 0;
            var stored = new byte[content.Length];
            stream.ReadExactly(stored);
            if (stream.Length != content.Length || !stored.AsSpan().SequenceEqual(content)) throw new IOException("The file did not read back.");
            if (_created.Count >= MaxRemembered) _created.Clear();
            if (DiskHandles.Identity(handle) is { } identity) _created[path] = identity;
        }
        catch
        {
            // this handle created the file, so it is this call's own: it goes through the same handle
            if (!DiskHandles.DeleteOnClose(handle)) throw new PartialFileLeftException("A part of the file could not be removed.");
            throw;
        }
    }

    public bool DeleteWrittenFile(string path, string sha256)
    {
        PathState there;
        try { there = State(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        // gone only if its folder can still be looked into: a drive taken out or a folder that was closed off says nothing about the file
        if (there == PathState.Missing) return Directory.Exists(Path.GetDirectoryName(path));
        if (there == PathState.Directory || new FileInfo(path).LinkTarget is not null) return false;
        using var handle = DiskHandles.OpenForDelete(path, wait: _heldInARow < MaxHeldInARow);
        if (handle is null)
        {
            _heldInARow++;
            return false;
        }

        _heldInARow = 0;
        // compared and marked on one handle that nothing else can open meanwhile
        var folder = DiskHandles.PhysicalPath(Path.GetDirectoryName(path)!);
        if (!DiskHandles.FinalPath(handle).Equals(Path.Combine(folder, Path.GetFileName(path)), StringComparison.OrdinalIgnoreCase)) return false;
        if (_created.TryGetValue(path, out var created) && DiskHandles.Identity(handle) != created) return false;
        using var stream = new FileStream(handle, FileAccess.Read);
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(sha256, StringComparison.OrdinalIgnoreCase)) return false;
        if (!DiskHandles.DeleteOnClose(handle)) return false;
        _created.TryRemove(path, out _);
        return true;
    }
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

    /// <summary>For tests: runs after the file was compared and before it is replaced, where another program could act.</summary>
    internal Action? BeforeSwap { get; set; }

    public string? Read() => File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>Replaces the file only while it still says what was read. The file keeps its access rights, and the text before keeps them
    /// too: it can hold the user's tokens.</summary>
    public void Write(string json, string? read)
    {
        // a settings file that is a link (dotfiles kept elsewhere) is written where it points, so the link stays
        var target = File.Exists(path) && new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true) is { } linked ? linked.FullName : path;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".privon-tmp";
        try
        {
            File.WriteAllText(temporary, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            if (!string.Equals(Read(), read, StringComparison.Ordinal)) throw new IOException("The settings file changed meanwhile.");
            BeforeSwap?.Invoke();
            var backup = path + BackupSuffix;
            if (!File.Exists(target)) File.Move(temporary, target);
            else if (string.Equals(Path.GetPathRoot(backup), Path.GetPathRoot(target), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Replace(temporary, target, backup); }
                catch (IOException) when (!File.Exists(target) && File.Exists(backup) && string.Equals(File.ReadAllText(backup), read, StringComparison.Ordinal))
                {
                    File.Move(backup, target);   // Windows had already set the original aside: it goes back where Claude Code looks
                    throw;
                }
            }
            else
            {
                File.Copy(target, backup, overwrite: true);
                File.Replace(temporary, target, destinationBackupFileName: null);
            }
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
