using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.PeParser;

/// <summary>
/// Extracts UniFFI metadata from ELF shared libraries (.so).
/// Parses ELF64 and ELF32 dynamic symbol tables and sections.
/// </summary>
public static class ElfMetadataExtractor
{
    public static bool IsElf(byte[] data)
    {
        return data != null &&
               data.Length >= 4 &&
               data[0] == 0x7F &&
               data[1] == (byte)'E' &&
               data[2] == (byte)'L' &&
               data[3] == (byte)'F';
    }

    public static ComponentInterface? Extract(string filePath)
    {
        var all = ExtractAll(filePath);
        return all.Count > 0 ? all[0] : null;
    }

    public static ComponentInterface? Extract(byte[] fileBytes)
    {
        var all = ExtractAll(fileBytes);
        return all.Count > 0 ? all[0] : null;
    }

    public static IReadOnlyList<ComponentInterface> ExtractAll(string filePath)
    {
        if (!File.Exists(filePath)) return Array.Empty<ComponentInterface>();
        var fi = new FileInfo(filePath);
        if (fi.Length > int.MaxValue) return Array.Empty<ComponentInterface>();
        byte[] fileBytes = File.ReadAllBytes(filePath);
        return ExtractAll(fileBytes);
    }

    public static IReadOnlyList<ComponentInterface> ExtractAll(byte[] fileBytes)
    {
        if (!IsElf(fileBytes) || fileBytes.Length < 52)
        {
            return Array.Empty<ComponentInterface>();
        }

        var exports = new UniffiSymbols();
        exports.AddRange(ExtractSymbols(fileBytes, archive: false));
        return exports.Metadata.BuildAll();
    }

    internal static List<(string Name, ArraySegment<byte> Data)> ExtractSymbols(byte[] data, bool archive)
    {
        var results = new List<(string, ArraySegment<byte>)>();
        if (!ElfLayout.TryRead(data, data.Length, out var layout) || (archive && !layout.Wide)) return results;

        var table = data.AsSpan(layout.Offset, layout.TableSize);
        int stride = layout.Wide ? 24 : 16;
        for (int i = 0; i < layout.Count; i++)
        {
            var symbols = layout.Section(table, i);
            // Archives contain relocatable objects with section-relative addresses.
            // Shared libraries may also expose SHT_DYNSYM with virtual addresses.
            if (symbols.Type != 2 && (archive || symbols.Type != 11)) continue;
            if (symbols.Link >= layout.Count || !BinaryView.Fits(data.Length, symbols.Offset, symbols.Size)) continue;
            var names = layout.Section(table, (int)symbols.Link);
            if (!BinaryView.Fits(data.Length, names.Offset, names.Size)) continue;

            int end = (int)(symbols.Offset + symbols.Size);
            for (int position = (int)symbols.Offset; position <= end - stride; position += stride)
            {
                var symbol = new BinaryView(data.AsSpan(position, stride), layout.LittleEndian);
                uint name = symbol.UInt32(0);
                if (name == 0 || name >= names.Size) continue;
                int start = (int)(names.Offset + name);
                int remaining = (int)(names.Size - name);
                if (!UniffiSymbols.HasPrefix(data, start, remaining)) continue;
                int terminator = Array.IndexOf(data, (byte)0, start, remaining);
                if (terminator < 0) continue;

                ushort index = symbol.UInt16(layout.Wide ? 6 : 14);
                if (index >= layout.Count) continue;
                var target = layout.Section(table, index);
                if (!BinaryView.Fits(data.Length, target.Offset, target.Size)) continue;
                ulong value = layout.Wide ? symbol.UInt64(8) : symbol.UInt32(4);
                ulong size = layout.Wide ? symbol.UInt64(16) : symbol.UInt32(8);
                if (!archive && value >= target.Address) value -= target.Address;
                if (value >= target.Size) continue;
                if (size == 0) size = target.Size - value;
                if (size > target.Size - value) continue;

                string symbolName = Encoding.ASCII.GetString(data, start, terminator - start);
                results.Add((symbolName, new ArraySegment<byte>(data, (int)(target.Offset + value), (int)size)));
            }
        }

        return results;
    }
}
