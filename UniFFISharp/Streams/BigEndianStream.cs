using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.ExceptionServices;
using System.Text;
using UniFFISharp.Exceptions;

namespace UniFFISharp.Streams;

/// <summary>Records handles embedded in wire buffers until Rust accepts ownership.</summary>
public struct LoweredHandles
{
    private List<(ulong Handle, Action<ulong> Release)>? _entries;

    internal void Add(ulong handle, Action<ulong> release)
    {
        (_entries ??= new()).Add((handle, release));
    }

    public void Release()
    {
        var entries = _entries;
        _entries = null;
        if (entries == null) return;
        ExceptionDispatchInfo? failure = null;
        while (entries.Count > 0)
        {
            int last = entries.Count - 1;
            var entry = entries[last];
            entries.RemoveAt(last);
            try { entry.Release(entry.Handle); }
            catch (Exception ex) { failure ??= ExceptionDispatchInfo.Capture(ex); }
        }
        failure?.Throw();
    }
}

public unsafe ref struct BigEndianStream
{
    private readonly byte* _ptr;
    private readonly long _len;
    private long _pos;
    internal LoweredHandles? PendingHandles;

    public void WriteOwnedHandle(ulong handle, Action<ulong> release)
    {
        try
        {
            WriteUInt64(handle);
            if (handle != 0 && PendingHandles is { } handles)
            {
                handles.Add(handle, release);
                PendingHandles = handles;
            }
        }
        catch
        {
            if (handle != 0) release(handle);
            throw;
        }
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowUnderflow() => throw new StreamUnderflowException();

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowUnderflow(string message) => throw new StreamUnderflowException(message);

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNegativeLength() => throw new ArgumentOutOfRangeException("length", "Stream length cannot be negative.");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNullPointer(string paramName) => throw new ArgumentException("Data pointer cannot be null when length is greater than zero.", paramName);

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInvalidPosition() => throw new ArgumentOutOfRangeException("value");

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNegativeBytesToRead() => throw new ArgumentOutOfRangeException("bytesToRead", "Bytes to read cannot be negative.");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public BigEndianStream(IntPtr data, long length)
    {
        if (length < 0) ThrowNegativeLength();
        if (length > 0 && data == IntPtr.Zero) ThrowNullPointer(nameof(data));
        _ptr = (byte*)data.ToPointer();
        _len = length;
        _pos = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public BigEndianStream(byte* ptr, long length)
    {
        if (length < 0) ThrowNegativeLength();
        if (length > 0 && ptr == null) ThrowNullPointer(nameof(ptr));
        _ptr = ptr;
        _len = length;
        _pos = 0;
    }

    public long Position
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _pos;
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        set
        {
            if ((ulong)value > (ulong)_len) ThrowInvalidPosition();
            _pos = value;
        }
    }

    public long Length
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _len;
    }

    public long Remaining
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _len - _pos;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HasRemaining() => _pos < _len;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void CheckRemaining(int bytesToRead)
    {
        if (bytesToRead < 0) ThrowNegativeBytesToRead();
        if ((ulong)(_len - _pos) < (ulong)bytesToRead) ThrowUnderflow();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt8(byte value)
    {
        if ((ulong)(_len - _pos) < 1) ThrowUnderflow();
        _ptr[_pos++] = value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt8(sbyte value) => WriteUInt8((byte)value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt16(ushort value)
    {
        if ((ulong)(_len - _pos) < 2) ThrowUnderflow();
        BinaryPrimitives.WriteUInt16BigEndian(new Span<byte>(_ptr + _pos, 2), value);
        _pos += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt16(short value)
    {
        if ((ulong)(_len - _pos) < 2) ThrowUnderflow();
        BinaryPrimitives.WriteInt16BigEndian(new Span<byte>(_ptr + _pos, 2), value);
        _pos += 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt32(uint value)
    {
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        BinaryPrimitives.WriteUInt32BigEndian(new Span<byte>(_ptr + _pos, 4), value);
        _pos += 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt32(int value)
    {
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        BinaryPrimitives.WriteInt32BigEndian(new Span<byte>(_ptr + _pos, 4), value);
        _pos += 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt64(ulong value)
    {
        if ((ulong)(_len - _pos) < 8) ThrowUnderflow();
        BinaryPrimitives.WriteUInt64BigEndian(new Span<byte>(_ptr + _pos, 8), value);
        _pos += 8;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt64(long value)
    {
        if ((ulong)(_len - _pos) < 8) ThrowUnderflow();
        BinaryPrimitives.WriteInt64BigEndian(new Span<byte>(_ptr + _pos, 8), value);
        _pos += 8;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteFloat32(float value)
    {
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        BinaryPrimitives.WriteSingleBigEndian(new Span<byte>(_ptr + _pos, 4), value);
        _pos += 4;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteFloat64(double value)
    {
        if ((ulong)(_len - _pos) < 8) ThrowUnderflow();
        BinaryPrimitives.WriteDoubleBigEndian(new Span<byte>(_ptr + _pos, 8), value);
        _pos += 8;
    }

    public void WriteString(string value)
    {
        value ??= string.Empty;
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        if (value.Length == 0)
        {
            WriteInt32(0);
            return;
        }

        long remaining = _len - (_pos + 4);
        if (remaining < 0) ThrowUnderflow();
        int available = remaining > int.MaxValue ? int.MaxValue : (int)remaining;

        if (!Encoding.UTF8.TryGetBytes(value.AsSpan(), new Span<byte>(_ptr + _pos + 4, available), out int bytesWritten))
        {
            ThrowUnderflow();
        }

        BinaryPrimitives.WriteInt32BigEndian(new Span<byte>(_ptr + _pos, 4), bytesWritten);
        _pos += 4 + bytesWritten;
    }

    public void WriteBytes(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return;
        WriteBytes(bytes, 0, bytes.Length);
    }

    public void WriteBytes(byte[] bytes, int offset, int count)
    {
        if (bytes == null) throw new ArgumentNullException(nameof(bytes));
        if (offset < 0 || count < 0 || offset + count > bytes.Length) throw new ArgumentOutOfRangeException();
        if (count == 0) return;

        if ((ulong)(_len - _pos) < (ulong)count) ThrowUnderflow();
        new ReadOnlySpan<byte>(bytes, offset, count).CopyTo(new Span<byte>(_ptr + _pos, count));
        _pos += count;
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0) return;
        if ((ulong)(_len - _pos) < (ulong)bytes.Length) ThrowUnderflow();
        bytes.CopyTo(new Span<byte>(_ptr + _pos, bytes.Length));
        _pos += bytes.Length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte ReadUInt8()
    {
        if ((ulong)(_len - _pos) < 1) ThrowUnderflow();
        return _ptr[_pos++];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public sbyte ReadInt8() => (sbyte)ReadUInt8();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ushort ReadUInt16()
    {
        if ((ulong)(_len - _pos) < 2) ThrowUnderflow();
        ushort val = BinaryPrimitives.ReadUInt16BigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 2));
        _pos += 2;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public short ReadInt16()
    {
        if ((ulong)(_len - _pos) < 2) ThrowUnderflow();
        short val = BinaryPrimitives.ReadInt16BigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 2));
        _pos += 2;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public uint ReadUInt32()
    {
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        uint val = BinaryPrimitives.ReadUInt32BigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 4));
        _pos += 4;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int ReadInt32()
    {
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        int val = BinaryPrimitives.ReadInt32BigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 4));
        _pos += 4;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ulong ReadUInt64()
    {
        if ((ulong)(_len - _pos) < 8) ThrowUnderflow();
        ulong val = BinaryPrimitives.ReadUInt64BigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 8));
        _pos += 8;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public long ReadInt64()
    {
        if ((ulong)(_len - _pos) < 8) ThrowUnderflow();
        long val = BinaryPrimitives.ReadInt64BigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 8));
        _pos += 8;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float ReadFloat32()
    {
        if ((ulong)(_len - _pos) < 4) ThrowUnderflow();
        float val = BinaryPrimitives.ReadSingleBigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 4));
        _pos += 4;
        return val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public double ReadFloat64()
    {
        if ((ulong)(_len - _pos) < 8) ThrowUnderflow();
        double val = BinaryPrimitives.ReadDoubleBigEndian(new ReadOnlySpan<byte>(_ptr + _pos, 8));
        _pos += 8;
        return val;
    }

    public string ReadString()
    {
        int length = ReadInt32();
        if (length < 0) ThrowUnderflow("Negative string length prefix encountered.");
        if (length == 0) return string.Empty;
        if ((ulong)(_len - _pos) < (ulong)length) ThrowUnderflow();
        string str = Encoding.UTF8.GetString(new ReadOnlySpan<byte>(_ptr + _pos, length));
        _pos += length;
        return str;
    }

    public byte[] ReadBytes(int length)
    {
        if (length < 0) throw new ArgumentOutOfRangeException(nameof(length), "Read length cannot be negative.");
        if (length == 0) return Array.Empty<byte>();
        if ((ulong)(_len - _pos) < (ulong)length) ThrowUnderflow();
        byte[] result = new byte[length];
        new ReadOnlySpan<byte>(_ptr + _pos, length).CopyTo(result);
        _pos += length;
        return result;
    }

    // Use the same byte swap in both directions. Treat floats as integer bits
    // to preserve NaN payloads and signed zero.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void CopyInWireOrder<T>(ReadOnlySpan<T> source, Span<T> destination) where T : unmanaged
    {
        if (!BitConverter.IsLittleEndian || sizeof(T) == 1)
            source.CopyTo(destination);
        else if (sizeof(T) == 2)
            BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<T, short>(source), MemoryMarshal.Cast<T, short>(destination));
        else if (sizeof(T) == 4)
            BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<T, int>(source), MemoryMarshal.Cast<T, int>(destination));
        else if (sizeof(T) == 8)
            BinaryPrimitives.ReverseEndianness(MemoryMarshal.Cast<T, long>(source), MemoryMarshal.Cast<T, long>(destination));
        else
            throw new NotSupportedException("Unsupported numeric width");
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteNumberList<T>(List<T>? value) where T : unmanaged
    {
        var source = CollectionsMarshal.AsSpan(value);
        WriteInt32(source.Length);
        if (source.IsEmpty) return;
        int bytes = checked(source.Length * sizeof(T));
        if (bytes > Remaining) ThrowUnderflow();
        CopyInWireOrder(source, new Span<T>(_ptr + _pos, source.Length));
        _pos += bytes;
    }

    private List<T> ReadNumberList<T>() where T : unmanaged
    {
        int count = ReadInt32();
        long bytes = (long)count * sizeof(T);
        if (count < 0 || bytes > Remaining)
            throw new UniffiException($"Corrupt stream: sequence count {count} exceeds remaining buffer bytes {Remaining}");

        // Writers use a checked int byte count. Reject an unrepresentable
        // payload before allocating or narrowing it to a span length.
        if (bytes > int.MaxValue)
            throw new UniffiException($"Corrupt stream: sequence byte length {bytes} exceeds the supported size");

        var list = new List<T>(count);
        if (count == 0) return list;
        CollectionsMarshal.SetCount(list, count);
        CopyInWireOrder(new ReadOnlySpan<T>(_ptr + _pos, count), CollectionsMarshal.AsSpan(list));
        _pos += bytes;
        return list;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt8List(List<byte>? value) => WriteNumberList(value);

    public List<byte> ReadUInt8List() => ReadNumberList<byte>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt8List(List<sbyte>? value) => WriteNumberList(value);

    public List<sbyte> ReadInt8List() => ReadNumberList<sbyte>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt16List(List<ushort>? value) => WriteNumberList(value);

    public List<ushort> ReadUInt16List() => ReadNumberList<ushort>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt16List(List<short>? value) => WriteNumberList(value);

    public List<short> ReadInt16List() => ReadNumberList<short>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt32List(List<uint>? value) => WriteNumberList(value);

    public List<uint> ReadUInt32List() => ReadNumberList<uint>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt32List(List<int>? value) => WriteNumberList(value);

    public List<int> ReadInt32List() => ReadNumberList<int>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUInt64List(List<ulong>? value) => WriteNumberList(value);

    public List<ulong> ReadUInt64List() => ReadNumberList<ulong>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteInt64List(List<long>? value) => WriteNumberList(value);

    public List<long> ReadInt64List() => ReadNumberList<long>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteFloat32List(List<float>? value) => WriteNumberList(value);

    public List<float> ReadFloat32List() => ReadNumberList<float>();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteFloat64List(List<double>? value) => WriteNumberList(value);

    public List<double> ReadFloat64List() => ReadNumberList<double>();
}
