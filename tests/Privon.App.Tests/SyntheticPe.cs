using System.Text;

namespace Privon.App.Tests;

// SYNTHETIC BYTES ONLY. The smallest PE32+ image that carries a version resource: headers, one ".rsrc" section, a three-level resource directory (RT_VERSION / 1 / 0x409)
// and a VS_VERSIONINFO with one string table per given ProductName. It is not runnable and not signed; it exists to show WHERE a product name is read from.
internal static class SyntheticPe
{
    private const int FileAlignment = 0x200;
    private const int SectionRva = 0x1000;

    public static byte[] WithVersionResource(string[] productNames, bool certificateCoversResource = false)
    {
        byte[] version = Block("VS_VERSION_INFO", new byte[52], text: false,
            Block("StringFileInfo", [], text: true,
                productNames.Select((name, index) => Block($"040904B{index}", [], text: true, StringEntry("ProductName", name))).ToArray()));

        // resource section: three directories (16 bytes header + one 8-byte entry each), one data entry (16 bytes), then the data
        var section = new MemoryStream();
        var w = new BinaryWriter(section);
        Directory(w, id: 16, child: 0x18, isDirectory: true);   // at 0x00: RT_VERSION
        Directory(w, id: 1, child: 0x30, isDirectory: true);    // at 0x18
        Directory(w, id: 0x409, child: 0x48, isDirectory: false); // at 0x30
        w.Write(SectionRva + 0x58); w.Write(version.Length); w.Write(0); w.Write(0); // at 0x48: data entry
        w.Write(version);
        int virtualSize = (int)section.Length;
        int rawSize = (virtualSize + FileAlignment - 1) / FileAlignment * FileAlignment;

        var file = new byte[FileAlignment + rawSize];
        var h = new BinaryWriter(new MemoryStream(file));
        h.Write((ushort)0x5A4D);                  // MZ
        h.BaseStream.Position = 0x3C; h.Write(0x80);
        h.BaseStream.Position = 0x80; h.Write(0x00004550);               // PE\0\0
        h.Write((ushort)0x8664); h.Write((ushort)1);                       // machine, one section
        h.BaseStream.Position = 0x80 + 20; h.Write((ushort)240);           // size of optional header
        int optional = 0x80 + 24;
        h.BaseStream.Position = optional; h.Write((ushort)0x20B);          // PE32+
        h.BaseStream.Position = optional + 108; h.Write(16);               // number of data directories
        h.BaseStream.Position = optional + 112 + 2 * 8; h.Write(SectionRva); h.Write(virtualSize);                          // resource directory
        if (certificateCoversResource)
        {
            h.BaseStream.Position = optional + 112 + 4 * 8; h.Write(FileAlignment + 0x58); h.Write(rawSize - 0x58);         // certificate table over the data
        }

        h.BaseStream.Position = optional + 240;
        h.Write(Encoding.ASCII.GetBytes(".rsrc\0\0\0"));
        h.Write(virtualSize); h.Write(SectionRva); h.Write(rawSize); h.Write(FileAlignment);
        section.ToArray().CopyTo(file, FileAlignment);
        return file;
    }

    private static void Directory(BinaryWriter w, int id, int child, bool isDirectory)
    {
        w.Write(0); w.Write(0); w.Write(0);                 // characteristics, timestamp, version
        w.Write((ushort)0); w.Write((ushort)1);             // no named entries, one id entry
        w.Write(id); w.Write(isDirectory ? child | unchecked((int)0x80000000) : child);
    }

    private static byte[] StringEntry(string key, string value)
    {
        byte[] bytes = Encoding.Unicode.GetBytes(value + "\0");
        return Block(key, bytes, text: true, valueLength: value.Length + 1);
    }

    private static byte[] Block(string key, byte[] value, bool text, params byte[][] children) => Block(key, value, text, value.Length, children);

    private static byte[] Block(string key, byte[] value, bool text, int valueLength, params byte[][] children)
    {
        var block = new MemoryStream();
        var w = new BinaryWriter(block);
        w.Write((ushort)0); w.Write((ushort)valueLength); w.Write((ushort)(text ? 1 : 0));
        w.Write(Encoding.Unicode.GetBytes(key + "\0"));
        Pad(block);
        w.Write(value);
        foreach (byte[] child in children)
        {
            Pad(block);
            w.Write(child);
        }

        var bytes = block.ToArray();
        BitConverter.GetBytes((ushort)bytes.Length).CopyTo(bytes, 0);
        return bytes;
    }

    private static void Pad(Stream stream)
    {
        while (stream.Length % 4 != 0) stream.WriteByte(0);
    }
}
