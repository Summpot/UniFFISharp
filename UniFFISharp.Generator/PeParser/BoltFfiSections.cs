using System;
using System.IO;
using AsmResolver.PE.File;

namespace UniFFISharp.Generator.PeParser;

internal static class BoltFfiSections
{
    internal const int RecordHeaderSize = 16;

    internal static byte[]? Find(ObjectImage image, byte[] header)
    {
        if (image.Size < 20) return null;
        if (ElfMetadataExtractor.IsElf(header)) return image.Size >= 64 ? Elf(image, header) : null;
        if (MachOCommands.IsThin(header)) return MachO(image, header);
        if (MachOCommands.IsFat(header))
        {
            byte[]? data = image.ReadAll();
            byte[]? slice = data == null ? null : MachOCommands.SelectSlice(data);
            return slice == null ? null : MachO(new ObjectImage(slice), slice);
        }
        if (header[0] == 'M' && header[1] == 'Z') return Pe(image);
        return Coff(image, header);
    }

    private static byte[]? Pe(ObjectImage image)
    {
        byte[]? data = image.ReadAll();
        if (data == null) return null;
        try
        {
            using var ms = new MemoryStream(data, false);
            var peFile = PEFile.FromStream(ms);
            foreach (var section in peFile.Sections)
            {
                string name = section.Name?.ToString().TrimEnd('\0') ?? string.Empty;
                if (name.Equals(".boltffi", StringComparison.OrdinalIgnoreCase))
                {
                    if (section.Contents is AsmResolver.IReadableSegment readable)
                    {
                        var reader = readable.CreateReader(readable.Offset, readable.GetPhysicalSize());
                        return reader.ReadBytes((int)reader.Length);
                    }
                }
            }
        }
        catch
        {
            // Fallback: raw COFF object section parsing
            return Coff(image, data);
        }

        return null;
    }

    private static byte[]? Coff(ObjectImage image, byte[] header)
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
            if (NameEquals(name, ".BOLTFFI")) return image.Read(offset, size);
        }
        return null;
    }

    private static byte[]? Elf(ObjectImage image, byte[] header)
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
            if (name[8] == 0 && NameEquals(name, ".BOLTFFI")) return image.Read(section.Offset, section.Size);
        }
        return null;
    }

    private static byte[]? MachO(ObjectImage image, byte[] header)
    {
        var commands = new MachOCommands(image, header);
        while (commands.NextSegment())
        {
            if (!NameEquals(commands.SegmentName, "") && !NameEquals(commands.SegmentName, "__DATA")) continue;
            for (int i = 0; i < commands.SectionCount; i++)
            {
                if (!NameEquals(commands.SectionName(i), "__BOLTFFI")) continue;
                var section = commands.Section(i);
                if (section.Size >= RecordHeaderSize && BinaryView.Fits(image.Size, section.Offset, section.Size))
                    return image.Read(section.Offset, section.Size);
            }
        }
        return null;
    }

    private static bool NameEquals(ReadOnlySpan<byte> bytes, string upper)
    {
        int end = bytes.IndexOf((byte)0);
        if (end >= 0) bytes = bytes.Slice(0, end);
        return bytes.Length == upper.Length && BinaryView.StartsWithAscii(bytes, upper);
    }
}
