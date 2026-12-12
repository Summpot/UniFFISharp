using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.PeParser;

/// <summary>
/// Extracts UniFFI metadata from Mach-O dynamic libraries (.dylib) on macOS.
/// Supports both single-architecture Mach-O (64-bit) and Universal / Fat binaries.
/// </summary>
public static class MachOMetadataExtractor
{
    public static bool IsMachO(byte[] data) => MachOCommands.IsThin(data) || MachOCommands.IsFat(data);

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
        if (!IsMachO(fileBytes) || fileBytes.Length < 32)
        {
            return Array.Empty<ComponentInterface>();
        }

        var exports = new UniffiSymbols();
        exports.AddRange(ExtractSymbols(fileBytes));
        return exports.Metadata.BuildAll();
    }

    internal static List<(string Name, ArraySegment<byte> Data)> ExtractSymbols(byte[] fileBytes)
    {
        var results = new List<(string, ArraySegment<byte>)>();
        byte[]? data = MachOCommands.SelectSlice(fileBytes);
        if (data == null) return results;

        var commands = new MachOCommands(new ObjectImage(data), data);
        var sections = new List<(ulong Address, ulong Size, uint Offset)>();
        while (commands.NextSegment())
        {
            for (int i = 0; i < commands.SectionCount; i++) sections.Add(commands.Section(i));
        }

        if (commands.Symbols is not { } table ||
            !BinaryView.Fits(data.Length, table.Offset, (ulong)table.Count * 16) ||
            !BinaryView.Fits(data.Length, table.Strings, table.Size)) return results;

        for (int i = 0; i < table.Count; i++)
        {
            int pos = (int)table.Offset + i * 16;
            var symbol = new BinaryView(data.AsSpan(pos, 16), commands.LittleEndian);
            uint index = symbol.UInt32(0);
            int sectionIndex = data[pos + 5] - 1;
            if (index == 0 || index >= table.Size || sectionIndex < 0 || sectionIndex >= sections.Count) continue;

            int start = (int)(table.Strings + index);
            if (data[start] == '_') start++;
            int remaining = (int)(table.Strings + table.Size) - start;
            if (!UniffiSymbols.HasPrefix(data, start, remaining)) continue;
            int end = Array.IndexOf(data, (byte)0, start, remaining);
            if (end < 0) continue;

            var section = sections[sectionIndex];
            ulong address = symbol.UInt64(8);
            if (address < section.Address || !BinaryView.Fits(data.Length, section.Offset, section.Size)) continue;
            ulong offset = address - section.Address;
            if (offset >= section.Size) continue;
            results.Add((Encoding.ASCII.GetString(data, start, end - start),
                new ArraySegment<byte>(data, (int)(section.Offset + offset), (int)(section.Size - offset))));
        }

        return results;
    }
}
