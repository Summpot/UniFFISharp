using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace UniFFISharp.Generator.PeParser;

internal static class ArchiveIndex
{
    internal static HashSet<long> FindMetadata(ArchiveReader archive, int maximum)
    {
        var result = new HashSet<long>();
        foreach (var member in archive.Members())
        {
            bool first = member.HeaderOffset == ArchiveReader.FirstHeader;
            bool bsd = member.Name.StartsWith("__.SYMDEF", StringComparison.Ordinal);
            if (!bsd && member.Name != "/") continue;

            byte[]? data = member.ReadBytes();
            if (data == null) continue;
            if (bsd)
            {
                bool wide = member.Name.StartsWith("__.SYMDEF_64", StringComparison.Ordinal);
                if (wide || !ReadBsd(data, 4, maximum, result))
                    ReadBsd(data, 8, maximum, result);
            }
            else if (first)
            {
                ReadFirst(data, maximum, result);
                continue; // The second linker member may name additional objects.
            }
            else
            {
                ReadSecond(data, maximum, result);
            }
            if (result.Count > 0) break;
        }
        return result;
    }

    // GNU and the first MSVC index store a big-endian offset per name.
    private static void ReadFirst(byte[] data, int maximum, HashSet<long> result)
    {
        if (data.Length < 4) return;
        uint count = BinaryPrimitives.ReadUInt32BigEndian(data);
        if (count > maximum || count > (data.Length - 4) / 4) return;
        foreach (int i in Matches(data, 4 + (int)count * 4, (int)count))
            result.Add(BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4 + i * 4)));
    }

    // The second MSVC index uses one-based indices into a separate offset table.
    private static void ReadSecond(byte[] data, int maximum, HashSet<long> result)
    {
        if (data.Length < 8) return;
        uint members = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (members > maximum || members > (data.Length - 8) / 4) return;

        int indices = 8 + (int)members * 4;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(indices - 4));
        if (count > maximum || count > (data.Length - indices) / 2) return;
        foreach (int i in Matches(data, indices + (int)count * 2, (int)count))
        {
            int entry = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(indices + i * 2));
            if (entry > 0 && entry <= members)
                result.Add(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(entry * 4)));
        }
    }

    private static IEnumerable<int> Matches(byte[] data, int position, int count)
    {
        for (int i = 0; i < count && position < data.Length; i++)
        {
            int end = Array.IndexOf(data, (byte)0, position);
            if (end < 0) yield break;
            if (UniffiSymbols.HasPrefix(data, position, end - position)) yield return i;
            position = end + 1;
        }
    }

    private static bool ReadBsd(byte[] data, int width, int maximum, HashSet<long> result)
    {
        ulong Word(int offset) => width == 4
            ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset))
            : BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset));

        if (data.Length < width * 2 || maximum < 0) return false;
        int stride = width * 2;
        ulong bytes = Word(0);
        if (bytes > (ulong)(data.Length - width * 2) || bytes % (uint)stride != 0 ||
            bytes / (uint)stride > (ulong)maximum) return false;
        int start = width * 2 + (int)bytes;
        ulong length = Word(start - width);
        if (length > (ulong)(data.Length - start)) return false;

        for (int pos = width; pos < start - width; pos += stride)
        {
            ulong index = Word(pos);
            if (index >= length) continue;
            int name = start + (int)index;
            if (data[name] == (byte)'_') name++;
            if (!UniffiSymbols.HasPrefix(data, name, start + (int)length - name)) continue;
            ulong offset = Word(pos + width);
            if (offset <= long.MaxValue) result.Add((long)offset);
        }
        return true;
    }
}
