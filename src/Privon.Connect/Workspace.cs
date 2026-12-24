using System.Security.Cryptography;
using System.Text;
using Privon.Detection;

namespace Privon.Connect;

/// <summary>What must be protected in a text, as the running PRIVON decides it (docs/app-connections.md §1): the candidates its policy protects or would ask about.</summary>
public delegate IReadOnlyList<CandidatePolicyDecision> SensitiveScanner(string text);

public sealed record WorkspaceEntry(string Name, string FullPath, bool IsDirectory, bool IsLink, long Length);

/// <summary>The files a connection works on. The app implements it over the disk; tests implement it in memory.</summary>
public interface IWorkspaceFiles
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    /// <summary>True for a symbolic link, junction or other reparse point.</summary>
    bool IsLink(string path);

    long FileLength(string path);

    /// <summary>The immediate children of a directory.</summary>
    IReadOnlyList<WorkspaceEntry> List(string directory);

    byte[] ReadAllBytes(string path);

    void CreateDirectory(string path);

    /// <summary>Writes a file that must not exist yet. Throws when it does.</summary>
    void WriteNewFile(string path, byte[] content);

    void DeleteFile(string path);
}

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

    /// <summary>A local, fully qualified path with no link anywhere on the way to it. Network and device paths are refused.</summary>
    public static bool IsPlainLocal(IWorkspaceFiles files, string path)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return false;
        for (var current = Full(path); !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((files.DirectoryExists(current) || files.FileExists(current)) && files.IsLink(current) && Path.GetDirectoryName(current) is not null) return false;
        }

        return true;
    }
}
