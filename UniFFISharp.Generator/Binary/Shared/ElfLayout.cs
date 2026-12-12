using System;

namespace UniFFISharp.Generator.PeParser;

internal readonly struct ElfLayout
{
    internal bool Wide { get; }
    internal bool LittleEndian { get; }
    internal int Offset { get; }
    internal int Stride { get; }
    internal int Count { get; }
    internal int Names { get; }
    internal int TableSize => Stride * Count;

    private ElfLayout(bool wide, bool littleEndian, int offset, int stride, int count, int names)
    {
        Wide = wide;
        LittleEndian = littleEndian;
        Offset = offset;
        Stride = stride;
        Count = count;
        Names = names;
    }

    internal static bool IsElf(ReadOnlySpan<byte> header) =>
        header.Length >= 4 && header[0] == 0x7F &&
        header[1] == (byte)'E' && header[2] == (byte)'L' && header[3] == (byte)'F';

    internal static bool TryRead(ReadOnlySpan<byte> header, int length, out ElfLayout layout)
    {
        layout = default;
        if (header.Length < 52) return false;
        bool wide = header[4] == 2;
        bool littleEndian = header[5] == 1;
        if (wide && header.Length < 64) return false;

        var view = new BinaryView(header, littleEndian);
        ulong offset = wide ? view.UInt64(40) : view.UInt32(32);
        int stride = view.UInt16(wide ? 58 : 46);
        int count = view.UInt16(wide ? 60 : 48);
        int names = view.UInt16(wide ? 62 : 50);
        if (stride < (wide ? 64 : 40) || count == 0 ||
            !BinaryView.Fits(length, offset, (ulong)count * (uint)stride)) return false;

        layout = new ElfLayout(wide, littleEndian, (int)offset, stride, count, names);
        return true;
    }

    internal (uint Name, uint Type, ulong Address, ulong Offset, ulong Size, uint Link)
        Section(ReadOnlySpan<byte> table, int index)
    {
        var entry = new BinaryView(table.Slice(index * Stride, Stride), LittleEndian);
        return Wide
            ? (entry.UInt32(0), entry.UInt32(4), entry.UInt64(16), entry.UInt64(24), entry.UInt64(32), entry.UInt32(40))
            : (entry.UInt32(0), entry.UInt32(4), entry.UInt32(12), entry.UInt32(16), entry.UInt32(20), entry.UInt32(24));
    }
}
