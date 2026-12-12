using System;

namespace UniFFISharp.Generator.PeParser;

internal static class BoltFfiSections
{
    internal const int RecordHeaderSize = 16;

    internal static byte[]? Coff(ObjectImage image, byte[] header)
    {
        if (image.Size < 20) return null;
        var file = new BinaryView(header, littleEndian: true);
        int count = file.UInt16(2);
        ulong strings = file.UInt32(8) + 18UL * file.UInt32(12);
        ulong firstSection = 20UL + file.UInt16(16);
        var sections = image.View(firstSection, (ulong)count * 40);
        for (int pos = 0; pos < sections.Length; pos += 40)
        {
            var entry = new BinaryView(sections.Slice(pos, 40), littleEndian: true);
            uint size = entry.UInt32(16);
            uint offset = entry.UInt32(20);
            if (size < RecordHeaderSize || !BinaryView.Fits(image.Size, offset, size)) continue;

            var name = sections.Slice(pos, 8);
            if (name[0] == '/')
            {
                // A long COFF name is a decimal index into the string table.
                int index = 0;
                int i = 1;
                while (i < name.Length && name[i] >= '0' && name[i] <= '9')
                    index = index * 10 + name[i++] - '0';
                while (i < name.Length && (name[i] == 0 || name[i] == ' ')) i++;
                if (i != name.Length || index < 4) continue;
                name = image.View(strings + (uint)index, 9);
                if (name.Length != 9 || name[8] != 0) continue;
            }
            if (IsSectionName(name)) return image.Read(offset, size);
        }
        return null;
    }

    internal static byte[]? Elf(ObjectImage image, byte[] header)
    {
        if (!ElfLayout.TryRead(header, image.Size, out var layout) || !layout.Wide || layout.Names >= layout.Count)
            return null;
        var table = image.View((ulong)layout.Offset, (ulong)layout.TableSize);
        if (table.IsEmpty) return null;
        var strings = layout.Section(table, layout.Names);
        var names = image.View(strings.Offset, strings.Size);

        for (int i = 0; i < layout.Count; i++)
        {
            var section = layout.Section(table, i);
            if (section.Size < RecordHeaderSize ||
                !BinaryView.Fits(image.Size, section.Offset, section.Size) ||
                !BinaryView.Fits(names.Length, section.Name, 9)) continue;
            var name = names.Slice((int)section.Name, 9);
            if (name[8] == 0 && IsSectionName(name)) return image.Read(section.Offset, section.Size);
        }
        return null;
    }

    private static bool IsSectionName(ReadOnlySpan<byte> name) =>
        name[0] == '.' && (name[1] | 0x20) == 'b' && (name[2] | 0x20) == 'o' &&
        (name[3] | 0x20) == 'l' && (name[4] | 0x20) == 't' && (name[5] | 0x20) == 'f' &&
        (name[6] | 0x20) == 'f' && (name[7] | 0x20) == 'i';
}
