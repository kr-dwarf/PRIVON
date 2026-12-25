using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Privon.App;

/// <summary>The few Windows file calls .NET does not offer: where a path really is, and removing exactly the file an open handle names, so
/// that what was checked and what is removed cannot be two different files (docs/app-connections.md §2).</summary>
internal static class DiskHandles
{
    private const uint GenericRead = 0x80000000, GenericWrite = 0x40000000, Delete = 0x00010000;
    private const uint ShareAll = 0x7, CreateNewFile = 1, OpenExisting = 3, Normal = 0x80, BackupSemantics = 0x02000000;
    private const uint ShareRead = 0x1, ShareDelete = 0x4;
    private const int DispositionInfo = 4, IdInfo = 18, InUse = 32;

    /// <summary>What tells one file from another on the same computer, whatever its name or content.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct FileIdentity(ulong Volume, ulong IdLow, ulong IdHigh);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FileIdentity info, int size);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformationByHandleW(
        SafeFileHandle file, IntPtr volumeName, uint volumeNameSize, IntPtr serial, IntPtr maxComponent, IntPtr flags, StringBuilder fileSystem, uint fileSystemSize);

    /// <summary>A mark no other file gets, or null. Only NTFS and ReFS give one: FAT and exFAT number a file by where its entry sits, so a
    /// later file can get the same number.</summary>
    public static string? Mark(SafeFileHandle handle)
    {
        var fileSystem = new StringBuilder(32);
        if (!GetVolumeInformationByHandleW(handle, IntPtr.Zero, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, fileSystem, (uint)fileSystem.Capacity)) return null;
        if (fileSystem.ToString() is not ("NTFS" or "ReFS")) return null;
        return GetFileInformationByHandleEx(handle, IdInfo, out var id, Marshal.SizeOf<FileIdentity>()) ? $"{id.Volume:x}:{id.IdHigh:x16}{id.IdLow:x16}" : null;
    }

    // these calls, unlike .NET's own, stop at 260 characters unless the path says it is meant literally
    internal static string Extended(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal)) return full;
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref int info, int size);

    private static IOException Failed() => new(new Win32Exception(Marshal.GetLastWin32Error()).Message);

    /// <summary>A handle that alone holds a file that did not exist before. It may read, write and delete it.</summary>
    public static SafeFileHandle CreateNew(string path)
    {
        var handle = CreateFileW(Extended(path), GenericRead | GenericWrite | Delete, 0, IntPtr.Zero, CreateNewFile, Normal, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var failure = Failed();
        handle.Dispose();
        throw failure;
    }

    /// <summary>A handle under which the content cannot change: others may still read the file, or remove it, as scanners and indexers do.
    /// Null when somebody writes to it or holds it against removal, or there is no right to remove it. A short hold is waited out.</summary>
    public static SafeFileHandle? OpenForDelete(string path, bool wait = true)
    {
        for (int attempt = 0; ; attempt++)
        {
            var handle = CreateFileW(Extended(path), GenericRead | Delete, ShareRead | ShareDelete, IntPtr.Zero, OpenExisting, Normal, IntPtr.Zero);
            if (!handle.IsInvalid) return handle;
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            if (error != InUse || !wait || attempt == 4) return null;
            Thread.Sleep(50);
        }
    }

    public static bool DeleteOnClose(SafeFileHandle handle)
    {
        int delete = 1;
        return !handle.IsClosed && SetFileInformationByHandle(handle, DispositionInfo, ref delete, sizeof(byte));
    }

    /// <summary>The path Windows gives the open file, as a drive path or \\server\share.</summary>
    public static string FinalPath(SafeFileHandle handle)
    {
        var buffer = new StringBuilder(32768);
        uint length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Capacity, 0);
        if (length == 0 || length >= buffer.Capacity) throw Failed();
        var path = buffer.ToString();
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return @"\\" + path[8..];
        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    /// <summary>The real location of the nearest part of the path that exists, with the rest as written.</summary>
    public static string PhysicalPath(string path)
    {
        var full = Path.GetFullPath(path);
        var rest = new Stack<string>();
        var current = full;
        while (!File.Exists(current) && !Directory.Exists(current))
        {
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent)) return full;   // no drive there at all: nothing can be read or written at it
            rest.Push(Path.GetFileName(current));
            current = parent;
        }

        using var handle = CreateFileW(Extended(current), 0, ShareAll, IntPtr.Zero, OpenExisting, BackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid) throw Failed();
        var real = FinalPath(handle);
        foreach (var part in rest) real = Path.Combine(real, part);
        return real;
    }
}
