using System.IO;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Privon.Connect;

namespace Privon.App;

/// <summary>The disk, for the connector rules. A symbolic link or junction counts as a link; a cloud placeholder does not.</summary>
internal sealed class DiskWorkspaceFiles : IWorkspaceFiles
{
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

    public string? WriteNewFile(string path, byte[] content)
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
            return DiskHandles.Mark(handle);
        }
        catch
        {
            // this handle created the file, so it is this call's own: it goes through the same handle
            if (!DiskHandles.DeleteOnClose(handle)) throw new PartialFileLeftException("A part of the file could not be removed.");
            throw;
        }
    }

    public bool DeleteWrittenFile(WrittenFile file)
    {
        var path = file.Path;
        PathState there;
        try { there = State(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        // gone only if its folder can still be looked into: a drive taken out or a folder that was closed off says nothing about the file
        if (there == PathState.Missing) return Directory.Exists(Path.GetDirectoryName(path));
        // without the mark taken when it was created, nothing shows that this is that file: it is left and reported
        if (file.Owner is null || there == PathState.Directory || new FileInfo(path).LinkTarget is not null) return false;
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
        if (!string.Equals(DiskHandles.Mark(handle), file.Owner, StringComparison.Ordinal)) return false;
        using var stream = new FileStream(handle, FileAccess.Read);
        if (!Convert.ToHexString(SHA256.HashData(stream)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase)) return false;
        return DiskHandles.DeleteOnClose(handle);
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

    /// <summary>0.6.0 (docs/lifetime.md §7): how long the record of a copy whose folder is gone is kept.</summary>
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromDays(90);

    public IReadOnlyList<CopyManifest> LoadAll() => [.. LoadWithPaths().Select(record => record.Manifest)];

    public IReadOnlyList<CopyRecordLine> List() =>
        [.. LoadWithPaths().Select(record => new CopyRecordLine(record.Manifest.Id, record.Manifest.SourceRoot, record.Manifest.CopyRoot, File.GetLastWriteTime(record.Path)))
            .OrderByDescending(line => line.Saved)];

    /// <summary>Deletes PRIVON's records with these ids. No copy folder or file is touched.</summary>
    public void Delete(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        foreach (var (path, manifest) in LoadWithPaths())
        {
            if (ids.Contains(manifest.Id)) File.Delete(path);
        }
    }

    /// <summary>Deletes records whose copy folder is gone and that have not changed for <see cref="AbandonedAfter"/>. Only for a folder on a fixed drive of
    /// this computer: on a removable or network drive the same letter can be another disk, so nothing is concluded there. A folder that cannot be looked
    /// at is not a folder that is gone.</summary>
    public int DeleteAbandoned(DateTime utcNow)
    {
        int removed = 0;
        foreach (var (path, manifest) in LoadWithPaths())
        {
            try
            {
                if (utcNow - File.GetLastWriteTimeUtc(path) < AbandonedAfter) continue;
                if (!IsOnAFixedDrive(manifest.CopyRoot) || !IsGone(manifest.CopyRoot)) continue;
                File.Delete(path);
                removed++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
            }
        }

        return removed;
    }

    private static bool IsOnAFixedDrive(string folder)
    {
        var root = Path.GetPathRoot(folder);
        if (root is not { Length: 3 } || root[1] != ':') return false;
        var drive = new DriveInfo(root);
        return drive.DriveType == DriveType.Fixed && drive.IsReady;
    }

    private static bool IsGone(string folder)
    {
        try
        {
            _ = File.GetAttributes(folder);
            return false;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return true;
        }
    }

    private IReadOnlyList<(string Path, CopyManifest Manifest)> LoadWithPaths()
    {
        if (!Directory.Exists(directory)) return [];
        var records = new List<(string, CopyManifest)>();
        foreach (var path in Directory.EnumerateFiles(directory, "*.bin"))
        {
            try
            {
                var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
                if (JsonSerializer.Deserialize<CopyManifest>(bytes) is { Version: CopyManifest.CurrentVersion } manifest) records.Add((path, manifest));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException)
            {
            }
        }

        return records;
    }
}

/// <summary>A settings change did happen, and what another program wrote at the same moment could not be put back: it is in
/// <see cref="KeptAt"/>. Not an <see cref="IOException"/>, so that it is never reported as "nothing was changed".</summary>
internal sealed class SettingsSetAsideException(string keptAt) : Exception("Another program's settings could not be put back.")
{
    public string KeptAt { get; } = keptAt;
}

/// <summary>The Claude Code user settings file (docs/app-connections.md §4). The text before a change is kept beside it.</summary>
internal sealed class ClaudeSettingsFile(string path)
{
    public const string BackupSuffix = ".privon-backup";
    private const int Attempts = 10;

    public static ClaudeSettingsFile ForCurrentUser()
    {
        var folder = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(folder)) folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        return new ClaudeSettingsFile(Path.Combine(folder, "settings.json"));
    }

    public string FilePath => path;

    /// <summary>For tests, where another program could act: before the last look at the file, between that look and the swap, and right after
    /// the new file took the settings file's name.</summary>
    internal Action? BeforeSwap { get; set; }

    internal Action? AtSwap { get; set; }

    internal Action? AfterSwap { get; set; }

    public string? Read() => File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>Replaces the file only while it still says what was read, and only where its access rights can be kept: the settings can hold
    /// the user's tokens. Refuses (an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>, nothing changed) when that cannot
    /// be assured. The file keeps its rights, and neither the passing file nor the earlier text is open to anyone the file was not.</summary>
    public void Write(string json, string? read)
    {
        try
        {
            Replace(json, read);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or ArgumentException)
        {
            throw new IOException("The access rights of the settings file could not be kept.", ex);
        }
    }

    private void Replace(string json, string? read)
    {
        // a settings file that is a link (dotfiles kept elsewhere) is written where it points, so the link stays
        var target = File.Exists(path) && new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true) is { } linked ? linked.FullName : path;
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        // Held while it is compared and replaced: nobody can write into it, and Windows turns away a rename onto a file that is open. Somebody
        // already writing into it makes this open fail, which refuses the change.
        using var held = File.Exists(target) ? new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete) : null;
        if (!string.Equals(held is null ? null : TextOf(held), read, StringComparison.Ordinal)) throw Changed();
        var rights = held is null ? null : RightsOf(target);
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(json);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".privon-tmp";
        try
        {
            CreateWith(temporary, bytes, rights);
            BeforeSwap?.Invoke();
            if (held is null)
            {
                File.Move(temporary, target);   // fails when a file appeared meanwhile
                return;
            }

            // The earlier text is kept before anything changes: if it cannot be, nothing changes.
            KeepBeside(held, rights!);
            // and what is there now must still be what was compared (a file deleted and written again is another file)
            if (!string.Equals(File.ReadAllText(target), read, StringComparison.Ordinal)) throw Changed();
            AtSwap?.Invoke();

            // what stands there at the moment of the swap is set aside, so it can be looked at and, if need be, put back
            var aside = target + "." + Guid.NewGuid().ToString("N") + ".privon-old";
            try
            {
                File.Replace(temporary, target, aside);
            }
            catch (IOException) when (!File.Exists(target) && File.Exists(aside))
            {
                File.Move(aside, target);   // Windows had already set the original aside: it goes back where Claude Code looks
                throw;
            }

            AfterSwap?.Invoke();
            bool compared;
            try { compared = string.Equals(File.ReadAllText(aside), read, StringComparison.Ordinal); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { compared = false; }
            if (compared)
            {
                Discard(aside);   // its text is kept in the backup, under the same rights
                return;
            }

            held.Dispose();   // Windows takes a replacing file only when nothing holds it
            PutBack(aside, target, temporary);
            throw Changed();
        }
        finally
        {
            // only what this call wrote is removed: after putting back, anything else found there is somebody's and stays
            if (File.Exists(temporary) && File.ReadAllBytes(temporary).AsSpan().SequenceEqual(bytes)) File.Delete(temporary);
        }
    }

    private static void PutBack(string aside, string target, string ours)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(target)) File.Replace(aside, target, ours);
                else File.Move(aside, target);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == Attempts) throw new SettingsSetAsideException(aside);
                Thread.Sleep(100);
            }
        }
    }

    // a reader may hold it for a moment; what stays carries the same rights as the settings file
    private static void Discard(string file)
    {
        for (int attempt = 1; attempt <= Attempts; attempt++)
        {
            try
            {
                File.Delete(file);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static IOException Changed() => new("The settings file changed meanwhile.");

    private static string TextOf(FileStream stream)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true);
        return reader.ReadToEnd();
    }

    // the access rules in force on a file, as rules of its own that nothing is added to by a folder
    private static FileSecurity RightsOf(string file)
    {
        var rights = new FileSecurity();
        rights.SetSecurityDescriptorSddlForm(
            new FileInfo(file).GetAccessControl(AccessControlSections.Access).GetSecurityDescriptorSddlForm(AccessControlSections.Access), AccessControlSections.Access);
        rights.SetAccessRuleProtection(isProtected: true, preserveInheritance: true);
        return rights;
    }

    private static string[] Rules(FileSecurity rights) =>
        [.. rights.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference.Value}:{(int)rule.FileSystemRights}:{rule.AccessControlType}").Order(StringComparer.Ordinal)];

    // Created with the rights already on it, and checked before a byte goes in: there is no moment at which more people can read it. A file
    // that cannot be finished does not stay.
    private static void CreateWith(string file, byte[] content, FileSecurity? rights)
    {
        var stream = rights is null
            ? new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)
            : new FileInfo(file).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions, FileShare.None, 4096, FileOptions.None, rights);
        try
        {
            using (stream)
            {
                if (rights is not null && !Rules(stream.GetAccessControl()).SequenceEqual(Rules(rights)))
                    throw new IOException("The access rights of the settings file could not be kept.");
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
        }
        catch
        {
            File.Delete(file);   // the name is this call's own
            throw;
        }
    }

    // a copy of the file as it was, under its rights, moved onto the backup's name within that folder
    private void KeepBeside(FileStream original, FileSecurity rights)
    {
        original.Position = 0;
        var content = new byte[original.Length];
        original.ReadExactly(content);
        var backup = path + BackupSuffix;
        var passing = backup + "." + Guid.NewGuid().ToString("N") + ".privon-tmp";
        CreateWith(passing, content, rights);
        try
        {
            File.Move(passing, backup, overwrite: true);
        }
        finally
        {
            if (File.Exists(passing)) File.Delete(passing);
        }
    }
}
