using System.Buffers.Binary;
using System.IO;
using System.Reflection.PortableExecutable;
using System.Text;

namespace Privon.Windows;

/// <summary>
/// PRIVON 0.4.8. The ProductName written INSIDE an executable's own version resource, parsed from the bytes of an already open file. The Windows version-information
/// functions are deliberately not used: they may take the strings from a separate <c>.mui</c> file beside the executable, which the executable's signature says nothing about.
///
/// Only bytes that an Authenticode signature covers are accepted: every read must lie inside a section's raw data and outside the certificate table (which is not hashed).
/// Every version resource, language and string table that names a product must name the same one.
///
/// Returns an empty string when the file, as it is, names no single product (not an executable, no version resource, disagreeing names, a structure that leaves the covered
/// bytes); <see langword="null"/> only when reading it failed, so that the caller does not remember a passing failure. It is a fact about a signed file only when the caller has
/// verified that file's signature as trusted.
/// </summary>
internal static class EmbeddedProductName
{
    private const int VersionResourceType = 16;
    private const int MaximumResourceBytes = 64 * 1024;
    private const int MaximumDirectoryEntries = 256;
    // The whole walk, not each directory: entries may all point at the same subdirectory or data. A real executable needs a few reads per language.
    private const int MaximumReads = 256;

    public static string? Read(Stream file)
    {
        try
        {
            file.Position = 0;
            var headers = new PEHeaders(file);
            if (headers.PEHeader is not { } optional || optional.ResourceTableDirectory.RelativeVirtualAddress == 0)
                return string.Empty;

            var image = new Image(file, headers);
            var names = new HashSet<string>(StringComparer.Ordinal);
            int root = optional.ResourceTableDirectory.RelativeVirtualAddress;
            foreach (var type in image.Entries(root, 0))
            {
                if (type.Id != VersionResourceType || !type.IsDirectory)
                    continue;

                foreach (var name in image.Entries(root, type.Offset))
                {
                    if (!name.IsDirectory)
                        return string.Empty;

                    foreach (var language in image.Entries(root, name.Offset))
                    {
                        if (language.IsDirectory)
                            return string.Empty;

                        byte[] data = image.Bytes(checked(root + language.Offset), 16);
                        int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
                        if (length <= 0 || length > MaximumResourceBytes)
                            return string.Empty;

                        CollectProductNames(image.Bytes(BinaryPrimitives.ReadInt32LittleEndian(data), length), names);
                    }
                }
            }

            return names.Count == 1 ? names.Single() : string.Empty;
        }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidDataException or OverflowException)
        {
            return string.Empty;
        }
        catch (Exception)
        {
            return null;
        }
    }

    // VS_VERSIONINFO > "StringFileInfo" > one table per language > (key, value) strings
    private static void CollectProductNames(byte[] resource, HashSet<string> names)
    {
        var root = Block.At(resource, 0, resource.Length);
        foreach (var info in root.Children(resource))
        {
            if (info.Key != "StringFileInfo")
                continue;

            foreach (var table in info.Children(resource))
            {
                foreach (var entry in table.Children(resource))
                {
                    if (entry.Key == "ProductName")
                        names.Add(Text(resource, entry.ValueStart, entry.End));
                }
            }
        }
    }

    private static string Text(byte[] data, int start, int end)
    {
        int at = start;
        while (at + 1 < end && (data[at] != 0 || data[at + 1] != 0))
            at += 2;

        return at > start ? Encoding.Unicode.GetString(data, start, at - start) : string.Empty;
    }

    private static int Aligned(int offset) => (offset + 3) & ~3;

    private readonly record struct Block(string Key, int ValueStart, int ValueBytes, int End)
    {
        public static Block At(byte[] data, int start, int limit)
        {
            if (start + 6 > limit)
                throw new InvalidDataException();

            int length = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(start));
            int valueLength = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(start + 2));
            bool isText = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(start + 4)) == 1;
            int end = start + length;
            if (length < 6 || end > limit)
                throw new InvalidDataException();

            int at = start + 6;
            while (at + 1 < end && (data[at] != 0 || data[at + 1] != 0))
                at += 2;

            if (at + 1 >= end)
                throw new InvalidDataException();

            string key = Encoding.Unicode.GetString(data, start + 6, at - (start + 6));
            int valueStart = Math.Min(Aligned(at + 2), end);
            return new Block(key, valueStart, isText ? valueLength * 2 : valueLength, end);
        }

        // only for blocks whose value is binary or empty (the root, StringFileInfo and a string table)
        public IEnumerable<Block> Children(byte[] data)
        {
            int at = Aligned(ValueStart + ValueBytes);
            while (at + 6 <= End)
            {
                var child = At(data, at, End);
                yield return child;
                at = Aligned(child.End);
            }
        }
    }

    private readonly record struct Entry(int Id, int Offset, bool IsDirectory);

    private sealed class Image(Stream file, PEHeaders headers)
    {
        private int _reads;

        /// <summary>Bytes at a virtual address, only if a section's raw data holds all of them and none lies in the certificate table.</summary>
        public byte[] Bytes(int address, int length)
        {
            if (++_reads > MaximumReads)
                throw new InvalidDataException();

            var certificates = headers.PEHeader!.CertificateTableDirectory; // the one "address" in the headers that is a file offset
            foreach (var section in headers.SectionHeaders)
            {
                long within = (long)address - section.VirtualAddress;
                if (within < 0 || within + length > section.SizeOfRawData || section.PointerToRawData < headers.PEHeader.SizeOfHeaders)
                    continue;

                long offset = section.PointerToRawData + within;
                if (offset + length > file.Length
                    || (certificates.Size != 0
                        && offset < (long)(uint)certificates.RelativeVirtualAddress + (uint)certificates.Size
                        && (uint)certificates.RelativeVirtualAddress < offset + length))
                {
                    break;
                }

                var bytes = new byte[length];
                file.Position = offset;
                file.ReadExactly(bytes);
                return bytes;
            }

            throw new InvalidDataException();
        }

        /// <summary>The id entries of the resource directory at <paramref name="offset"/> from the root; named entries are of no interest here.</summary>
        public List<Entry> Entries(int root, int offset)
        {
            byte[] header = Bytes(checked(root + offset), 16);
            int named = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(12));
            int count = named + BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(14));
            if (count > MaximumDirectoryEntries)
                throw new InvalidDataException();

            var entries = new List<Entry>(count);
            if (count == 0)
                return entries;

            byte[] table = Bytes(checked(root + offset + 16), count * 8);
            for (int i = named; i < count; i++)
            {
                int id = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(i * 8));
                int child = BinaryPrimitives.ReadInt32LittleEndian(table.AsSpan(i * 8 + 4));
                entries.Add(new Entry(id, child & 0x7FFFFFFF, child < 0));
            }

            return entries;
        }
    }
}
