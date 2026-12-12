using System;
using System.Buffers.Binary;

namespace UniFFISharp.Generator.PeParser;

internal readonly ref struct BinaryView(ReadOnlySpan<byte> bytes, bool littleEndian)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;

    internal static bool Fits(int length, ulong offset, ulong size) =>
        offset <= (ulong)length && size <= (ulong)length - offset;

    internal static bool StartsWithAscii(ReadOnlySpan<byte> bytes, string upper)
    {
        if (bytes.Length < upper.Length) return false;
        for (int i = 0; i < upper.Length; i++)
        {
            int value = bytes[i];
            if (value >= 'a' && value <= 'z') value -= 'a' - 'A';
            if (value != upper[i]) return false;
        }
        return true;
    }

    internal ushort UInt16(int offset) => littleEndian
        ? BinaryPrimitives.ReadUInt16LittleEndian(_bytes.Slice(offset))
        : BinaryPrimitives.ReadUInt16BigEndian(_bytes.Slice(offset));

    internal uint UInt32(int offset) => littleEndian
        ? BinaryPrimitives.ReadUInt32LittleEndian(_bytes.Slice(offset))
        : BinaryPrimitives.ReadUInt32BigEndian(_bytes.Slice(offset));

    internal ulong UInt64(int offset) => littleEndian
        ? BinaryPrimitives.ReadUInt64LittleEndian(_bytes.Slice(offset))
        : BinaryPrimitives.ReadUInt64BigEndian(_bytes.Slice(offset));
}
