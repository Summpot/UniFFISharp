using System;
using System.Buffers.Binary;

namespace UniFFISharp.Generator.PeParser;

// Load commands belong to a single 64-bit slice. A segment may only describe
// sections inside its own command, even when more bytes follow in the image.
internal ref struct MachOCommands
{
    private const uint Little64 = 0xFEEDFACF;
    private const uint Big64 = 0xCFFAEDFE;
    private const uint Fat = 0xCAFEBABE;
    private const uint SwappedFat = 0xBEBAFECA;
    private const uint Arm64 = 0x0100000C;
    private const uint X86_64 = 0x01000007;

    private ReadOnlySpan<byte> _remaining;
    private ReadOnlySpan<byte> _segment;
    private uint _count;
    internal bool LittleEndian { get; }
    internal int SectionCount { get; private set; }
    internal (uint Offset, uint Count, uint Strings, uint Size)? Symbols { get; private set; }

    internal static bool IsThin(byte[] header) =>
        header != null && header.Length >= 4 && BinaryPrimitives.ReadUInt32LittleEndian(header) is Little64 or Big64;

    internal static bool IsFat(byte[] header) =>
        header != null && header.Length >= 4 && BinaryPrimitives.ReadUInt32BigEndian(header) is Fat or SwappedFat;

    internal static byte[]? SelectSlice(byte[] data)
    {
        if (IsThin(data)) return data;
        if (!IsFat(data) || data.Length < 8) return null;

        var view = new BinaryView(data, BinaryPrimitives.ReadUInt32BigEndian(data) == SwappedFat);
        uint count = view.UInt32(4);
        if (count > (data.Length - 8) / 20) return null;
        uint offset = 0, size = 0;
        for (int i = 0; i < count; i++)
        {
            int pos = 8 + i * 20;
            uint cpu = view.UInt32(pos);
            if (cpu != Arm64 && (cpu != X86_64 || offset != 0)) continue;
            offset = view.UInt32(pos + 8);
            size = view.UInt32(pos + 12);
            if (cpu == Arm64) break;
        }

        if (offset == 0 || size < 32 || !BinaryView.Fits(data.Length, offset, size)) return null;
        var slice = data.AsSpan((int)offset, (int)size).ToArray();
        return IsThin(slice) ? slice : null;
    }

    internal MachOCommands(ObjectImage image, byte[] header) : this()
    {
        if (image.Size < 32 || !IsThin(header)) return;
        LittleEndian = BinaryPrimitives.ReadUInt32LittleEndian(header) == Little64;
        var view = new BinaryView(header, LittleEndian);
        _count = view.UInt32(16);
        _remaining = image.View(32, view.UInt32(20));
    }

    internal bool NextSegment()
    {
        while (_count > 0 && _remaining.Length >= 8)
        {
            _count--;
            var command = new BinaryView(_remaining, LittleEndian);
            uint kind = command.UInt32(0);
            uint size = command.UInt32(4);
            if (size < 8 || size > _remaining.Length) return false;
            var bytes = _remaining.Slice(0, (int)size);
            _remaining = _remaining.Slice((int)size);
            if (kind == 2 && size >= 24) // LC_SYMTAB
            {
                Symbols = (command.UInt32(8), command.UInt32(12), command.UInt32(16), command.UInt32(20));
            }
            if (kind != 0x19 || size < 72) continue; // LC_SEGMENT_64
            uint sections = command.UInt32(64);
            if (sections > (size - 72) / 80) return false;
            _segment = bytes;
            SectionCount = (int)sections;
            return true;
        }
        return false;
    }

    internal ReadOnlySpan<byte> SegmentName => _segment.Slice(8, 16);
    internal ReadOnlySpan<byte> SectionName(int index) => _segment.Slice(72 + index * 80, 16);

    internal (ulong Address, ulong Size, uint Offset) Section(int index)
    {
        var section = new BinaryView(_segment.Slice(72 + index * 80, 80), LittleEndian);
        return (section.UInt64(32), section.UInt64(40), section.UInt32(48));
    }
}
