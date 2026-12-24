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

    /// <summary>For tests: runs right after the new file took the settings file's name.</summary>
    internal Action? AfterSwap { get; set; }

    public string? Read() => File.Exists(path) ? File.ReadAllText(path) : null;

    /// <summary>Replaces the file only while it still says what was read, and only where its access rights can be kept: the settings can hold
    /// the user's tokens. Refuses (an <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>) when that cannot be assured.
    /// The file keeps its rights, and neither the passing file nor the earlier text is open to anyone the file was not.</summary>
    public void Write(string json, string? read)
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

            // What stood there at the moment of the swap is set aside, so it can be looked at and, if need be, put back.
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
            try
            {
                // a file deleted and written again in between is not the one that was compared
                if (!string.Equals(File.ReadAllText(aside), read, StringComparison.Ordinal)) throw Changed();
                KeepBeside(aside, rights!);
            }
            catch when (File.Exists(aside))
            {
                held.Dispose();   // Windows takes a replacing file only when nothing holds it
                File.Replace(aside, target, temporary);
                throw;
            }
        }
        finally
        {
            // only what this call wrote is removed: after putting back, anything else found there is somebody's and stays
            if (File.Exists(temporary) && File.ReadAllBytes(temporary).AsSpan().SequenceEqual(bytes)) File.Delete(temporary);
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

    // Created with the rights already on it, and checked before a byte goes in: there is no moment at which more people can read it.
    private static void CreateWith(string file, byte[] content, FileSecurity? rights)
    {
        using var stream = rights is null
            ? new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)
            : new FileInfo(file).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions, FileShare.None, 4096, FileOptions.None, rights);
        if (rights is not null && !Rules(stream.GetAccessControl()).SequenceEqual(Rules(rights)))
            throw new IOException("The access rights of the settings file could not be kept.");
        stream.Write(content);
        stream.Flush(flushToDisk: true);
    }

    private void KeepBeside(string original, FileSecurity rights)
    {
        var backup = path + BackupSuffix;
        if (string.Equals(Path.GetPathRoot(backup), Path.GetPathRoot(original), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(original, backup, overwrite: true);   // the original file itself, rights and all
            return;
        }

        var passing = backup + "." + Guid.NewGuid().ToString("N") + ".privon-tmp";
        try
        {
            CreateWith(passing, File.ReadAllBytes(original), rights);
            File.Move(passing, backup, overwrite: true);
        }
        finally
        {
            if (File.Exists(passing)) File.Delete(passing);
        }

        File.Delete(original);
    }
}
