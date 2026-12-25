using System.Security.Cryptography;
using System.Text;
using Privon.Detection;

namespace Privon.Connect;

/// <summary>What must be protected in a text, as the running PRIVON decides it (docs/app-connections.md §1): the candidates its policy protects or would ask about.</summary>
public delegate IReadOnlyList<CandidatePolicyDecision> SensitiveScanner(string text);

public sealed record WorkspaceEntry(string Name, string FullPath, bool IsDirectory, bool IsLink, long Length);

/// <summary>What is at a path. "Cannot be told" is not one of these: it is an exception, never "nothing there".</summary>
public enum PathState { Missing, File, Directory }

/// <summary>The files a connection works on. The app implements it over the disk; tests implement it in memory.</summary>
public interface IWorkspaceFiles
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    /// <summary>True for a symbolic link, junction or other reparse point.</summary>
    bool IsLink(string path);

    /// <summary>What is there, throwing when that cannot be told (the yes/no questions above answer "no" then). A name Windows would never
    /// accept is <see cref="PathState.Missing"/>: nothing can be there.</summary>
    PathState State(string path);

    /// <summary>Where a link points, as stored in it, without following it. Null when the path is no link.</summary>
    string? LinkTarget(string path);

    long FileLength(string path);

    /// <summary>The immediate children of a directory.</summary>
    IReadOnlyList<WorkspaceEntry> List(string directory);

    byte[] ReadAllBytes(string path);

    void CreateDirectory(string path);

    /// <summary>Where a path really is: substituted and mapped drives followed, so a network folder starts with two separators. Parts that do
    /// not exist yet are kept as written. Throws when Windows cannot tell.</summary>
    string PhysicalPath(string path);

    /// <summary>Writes a file that must not exist yet, at the place the path names, and reads it back before letting go of it. Throws when the
    /// file exists, would be created elsewhere or does not read back. A call that fails removes what it created and nothing else;
    /// <see cref="PartialFileLeftException"/> when even that could not be removed. Returns the mark that tells this file from any other, or
    /// null where the file system gives none: such a file is never removed again, because it cannot be shown to be this one.</summary>
    string? WriteNewFile(string path, byte[] content);

    /// <summary>Removes the file only when it is shown to be the one this run created -- its mark -- and still holds what was written. The same
    /// content at the same path is not proof. False when it stays: ownership cannot be told, or it could not be removed.</summary>
    bool DeleteWrittenFile(WrittenFile file);
}

/// <summary>A write failed and the part it had stored could not be removed again.</summary>
public sealed class PartialFileLeftException(string message) : IOException(message);

/// <summary>A file a run created, with what it takes to know it again, so that a later cleanup never removes something else.</summary>
public sealed record WrittenFile(string Path, string Sha256, string? Owner);

public enum TextKind { Utf8, Utf8Bom, Utf16Little, Utf16Big }

/// <summary>Text files a connection can read exactly: UTF-8 (with or without a byte order mark) and UTF-16 with one. Anything else is not text here.</summary>
public static class TextFiles
{
    public const long MaxBytes = 5 * 1024 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding StrictLittle = new(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true);
    private static readonly UnicodeEncoding StrictBig = new(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true);

    public static bool TryDecode(byte[] bytes, out string text, out TextKind kind)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        text = "";
        kind = TextKind.Utf8;
        try
        {
            ReadOnlySpan<byte> data = bytes;
            if (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) { kind = TextKind.Utf8Bom; text = StrictUtf8.GetString(data[3..]); }
            else if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) { kind = TextKind.Utf16Little; text = StrictLittle.GetString(data[2..]); }
            else if (data.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) { kind = TextKind.Utf16Big; text = StrictBig.GetString(data[2..]); }
            else text = StrictUtf8.GetString(data);
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (!text.Contains('\0')) return true;
        text = "";
        return false;
    }

    public static byte[] Encode(string text, TextKind kind) => kind switch
    {
        TextKind.Utf8Bom => [0xEF, 0xBB, 0xBF, .. StrictUtf8.GetBytes(text)],
        TextKind.Utf16Little => [0xFF, 0xFE, .. StrictLittle.GetBytes(text)],
        TextKind.Utf16Big => [0xFE, 0xFF, .. StrictBig.GetBytes(text)],
        _ => StrictUtf8.GetBytes(text),
    };

    public static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
}

/// <summary>Where folders may sit relative to each other. Compared as full paths, case ignored (Windows).</summary>
public static class PathRules
{
    public static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    public static bool IsSameOrInside(string path, string root)
    {
        var p = Full(path);
        var r = Full(root);
        return p.Equals(r, StringComparison.OrdinalIgnoreCase)
            || p.StartsWith(Path.EndsInDirectorySeparator(r) ? r : r + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when either folder is the other or contains it.</summary>
    public static bool Overlap(string left, string right) => IsSameOrInside(left, right) || IsSameOrInside(right, left);

    /// <summary>A local, fully qualified path with no link anywhere on the way to it. Network and device paths are refused, also when a drive
    /// letter stands for one.</summary>
    public static bool IsPlainLocal(IWorkspaceFiles files, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || IsShare(path)) return false;
        if (Physical(files, path) is not { } real || IsShare(real)) return false;
        for (var current = Full(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((files.DirectoryExists(current) || files.FileExists(current)) && files.IsLink(current) && Path.GetDirectoryName(current) is not null) return false;
        }

        return true;
    }

    /// <summary>True when an ordinary path to this place reaches a device and not the file. A file can still carry such a name (Git Bash and
    /// others can make one), and then what it holds cannot be checked or copied this way. Which names are devices differs between Windows
    /// versions, so Windows is asked.</summary>
    public static bool ReachesDevice(string fullPath) => Path.GetFullPath(fullPath).StartsWith(@"\\.\", StringComparison.Ordinal);

    private static bool IsShare(string path) => path.Length > 1 && path[0] is '\\' or '/' && path[1] is '\\' or '/';

    /// <summary>Null when the real place cannot be told.</summary>
    public static string? Physical(IWorkspaceFiles files, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        try
        {
            return files.PhysicalPath(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary><see cref="Overlap(string, string)"/> as written and where the folders really are.</summary>
    public static bool Overlap(IWorkspaceFiles files, string left, string right) =>
        Overlap(left, right) || (Physical(files, left) is { } a && Physical(files, right) is { } b && Overlap(a, b));
}
