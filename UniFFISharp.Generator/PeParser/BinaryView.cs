using System;
using System.Buffers.Binary;

namespace UniFFISharp.Generator.PeParser;

internal readonly ref struct BinaryView(ReadOnlySpan<byte> bytes, bool littleEndian)
{
    private readonly ReadOnlySpan<byte> _bytes = bytes;

    internal static bool Fits(int length, ulong offset, ulong size) =>
        offset <= (ulong)length && size <= (ulong)length - offset;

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
