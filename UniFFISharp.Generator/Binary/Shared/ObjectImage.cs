using System;
using System.IO;

namespace UniFFISharp.Generator.PeParser;

// Offsets are relative to the object, even inside a multi-gigabyte archive.
// In-memory tables are views. Streamed tables and payloads are read on demand.
internal readonly struct ObjectImage
{
    private readonly byte[]? _data;
    private readonly Stream? _stream;
    private readonly long _start;
    internal int Size { get; }

    internal ObjectImage(byte[] data) : this()
    {
        _data = data;
        Size = data.Length;
    }

    internal ObjectImage(Stream stream, long start, int size) : this()
    {
        _stream = stream;
        _start = start;
        Size = size;
    }

    internal ReadOnlySpan<byte> View(ulong offset, ulong size)
    {
        if (!BinaryView.Fits(Size, offset, size)) return default;
        if (_data != null) return _data.AsSpan((int)offset, (int)size);
        return Read(offset, size);
    }

    internal byte[]? ReadAll() => _data ?? Read(0, (ulong)Size);

    internal byte[]? Read(ulong offset, ulong size)
    {
        if (!BinaryView.Fits(Size, offset, size)) return null;
        if (_data != null) return _data.AsSpan((int)offset, (int)size).ToArray();

        _stream!.Position = _start + (long)offset;
        byte[] result = new byte[(int)size];
        return ArchiveReader.ReadExactly(_stream, result, result.Length) ? result : null;
    }
}
