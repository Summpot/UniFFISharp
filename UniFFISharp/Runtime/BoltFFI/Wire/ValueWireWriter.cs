using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace UniFFISharp.BoltFfi;

public delegate void ValueWireWriterFunc<in T>(ref ValueWireWriter writer, T value);

/// <summary>
/// Stack-first ref-struct binary encoder for BoltFFI wire payloads.
/// Uses caller-provided stack buffer and falls back to <see cref="ArrayPool{T}.Shared"/> when exceeded.
/// Always call <see cref="Dispose"/> (e.g. <c>using var writer = new ValueWireWriter(stackalloc byte[256]);</c>).
/// </summary>
public unsafe ref struct ValueWireWriter
{
    private Span<byte> _buf;
    private byte[]? _rented;
    private int _pos;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueWireWriter(Span<byte> initialBuffer)
    {
        _buf = initialBuffer;
        _rented = null;
        _pos = 0;
    }

    public readonly int Length => _pos;
    public readonly ReadOnlySpan<byte> WrittenSpan => _buf.Slice(0, _pos);
    public readonly ReadOnlySpan<byte> RawBufferSpan => _buf;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Dispose()
    {
        byte[]? rented = _rented;
        if (rented != null)
        {
            _rented = null;
            _buf = default;
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void EnsureCapacity(int count)
    {
        if ((uint)count > (uint)(_buf.Length - _pos))
        {
            Grow(count);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Grow(int additional)
    {
        int needed = checked(_pos + additional);
        int newCap = Math.Max(Math.Max(_buf.Length * 2, 256), needed);
        byte[] newBuf = ArrayPool<byte>.Shared.Rent(newCap);
        if (_pos > 0)
        {
            _buf.Slice(0, _pos).CopyTo(newBuf);
        }
        byte[]? old = _rented;
        _rented = newBuf;
        _buf = newBuf;
        if (old != null)
        {
            ArrayPool<byte>.Shared.Return(old);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void WriteNumber<T>(T value) where T : unmanaged
    {
        int size = Unsafe.SizeOf<T>();
        EnsureCapacity(size);
        WireEncoding.Number(_buf.Slice(_pos, size), value);
        _pos += size;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteBool(bool val) => WriteU8(val ? (byte)1 : (byte)0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteI8(sbyte val) => WriteU8((byte)val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteU8(byte val)
    {
        EnsureCapacity(1);
        _buf[_pos++] = val;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteI16(short val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteU16(ushort val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteI32(int val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteU32(uint val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteI64(long val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteU64(ulong val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteF32(float val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteF64(double val) => WriteNumber(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteNInt(nint val) => WriteI64(val);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteNUInt(nuint val) => WriteU64(val);

    public void WriteString(string? str)
    {
        EnsureCapacity(WireEncoding.StringCapacity(str));
        _pos += WireEncoding.WriteString(_buf[_pos..], str);
    }

    public void WriteBytes(byte[]? bytes) => WriteBytes(bytes.AsSpan());

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        int needed = checked(sizeof(uint) + bytes.Length);
        // Keep the source alive if growth will return the rented array it aliases.
        if (_rented != null && needed > _buf.Length - _pos && bytes.Overlaps(_buf))
            bytes = bytes.ToArray();
        EnsureCapacity(needed);
        _pos += WireEncoding.WriteBytes(_buf[_pos..], bytes);
    }

    public void WriteDuration(TimeSpan duration)
    {
        var (seconds, nanos) = WireEncoding.Split(duration);
        WriteI64(seconds);
        WriteI32(nanos);
    }

    public void WriteDateTime(DateTimeOffset dateTime) => WriteDuration(dateTime - DateTimeOffset.UnixEpoch);

    public void WriteGuid(Guid guid)
    {
        EnsureCapacity(16);
        WireEncoding.WriteGuid(_buf[_pos..], guid);
        _pos += 16;
    }

    public void WriteUri(Uri uri) => WriteString(uri.ToString());

    public void WriteArray<T>(T[]? items, ValueWireWriterFunc<T> elementWriter)
    {
        if (items == null || items.Length == 0)
        {
            WriteU32(0);
            return;
        }
        WriteU32((uint)items.Length);
        ReadOnlySpan<T> span = items;
        for (int i = 0; i < span.Length; i++)
        {
            elementWriter(ref this, span[i]);
        }
    }

    public void WriteList<T>(List<T>? items, ValueWireWriterFunc<T> elementWriter)
    {
        if (items == null || items.Count == 0)
        {
            WriteU32(0);
            return;
        }
        WriteU32((uint)items.Count);
        ReadOnlySpan<T> span = CollectionsMarshal.AsSpan(items);
        for (int i = 0; i < span.Length; i++)
        {
            elementWriter(ref this, span[i]);
        }
    }

    public void WriteList<T>(IReadOnlyList<T>? items, ValueWireWriterFunc<T> elementWriter)
    {
        if (items is List<T> list)
        {
            WriteList(list, elementWriter);
            return;
        }
        if (items is T[] array)
        {
            WriteArray(array, elementWriter);
            return;
        }
        if (items == null || items.Count == 0)
        {
            WriteU32(0);
            return;
        }
        int count = items.Count;
        WriteU32((uint)count);
        for (int i = 0; i < count; i++)
        {
            elementWriter(ref this, items[i]);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void WriteUnmanaged<T>(in T value) where T : unmanaged
    {
        int size = Unsafe.SizeOf<T>();
        EnsureCapacity(size);
        MemoryMarshal.Write(_buf.Slice(_pos, size), in value);
        _pos += size;
    }

    public void WriteUnmanagedList<T>(IReadOnlyList<T>? items) where T : unmanaged
    {
        int count = items?.Count ?? 0;
        WriteU32((uint)count);
        if (count == 0) return;
        int bytes = checked(count * Unsafe.SizeOf<T>());
        EnsureCapacity(bytes);
        WireEncoding.CopyUnmanaged(_buf.Slice(_pos, bytes), items!, count);
        _pos += bytes;
    }

    public void WriteMap<TKey, TValue>(Dictionary<TKey, TValue>? map, ValueWireWriterFunc<TKey> keyWriter, ValueWireWriterFunc<TValue> valueWriter)
        where TKey : notnull
    {
        if (map == null || map.Count == 0)
        {
            WriteU32(0);
            return;
        }
        WriteU32((uint)map.Count);
        foreach (var kvp in map)
        {
            keyWriter(ref this, kvp.Key);
            valueWriter(ref this, kvp.Value);
        }
    }

    public void WriteMap<TKey, TValue>(IReadOnlyDictionary<TKey, TValue>? map, ValueWireWriterFunc<TKey> keyWriter, ValueWireWriterFunc<TValue> valueWriter)
    {
        if (map == null || map.Count == 0)
        {
            WriteU32(0);
            return;
        }
        WriteU32((uint)map.Count);
        foreach (var kvp in map)
        {
            keyWriter(ref this, kvp.Key);
            valueWriter(ref this, kvp.Value);
        }
    }

    public void WriteSet<T>(HashSet<T>? items, ValueWireWriterFunc<T> elementWriter)
    {
        if (items == null || items.Count == 0)
        {
            WriteU32(0);
            return;
        }
        WriteU32((uint)items.Count);
        foreach (var item in items)
        {
            elementWriter(ref this, item);
        }
    }

    public void WriteSet<T>(IReadOnlyCollection<T>? items, ValueWireWriterFunc<T> elementWriter)
    {
        if (items is HashSet<T> set)
        {
            WriteSet(set, elementWriter);
            return;
        }
        if (items == null || items.Count == 0)
        {
            WriteU32(0);
            return;
        }
        WriteU32((uint)items.Count);
        foreach (var item in items)
        {
            elementWriter(ref this, item);
        }
    }

    public void WriteOption<T>(T? value, ValueWireWriterFunc<T> valueWriter) where T : class
    {
        WriteBool(value != null);
        if (value != null) valueWriter(ref this, value);
    }

    public void WriteOptionValue<T>(T? value, ValueWireWriterFunc<T> valueWriter) where T : struct
    {
        WriteBool(value.HasValue);
        if (value.HasValue) valueWriter(ref this, value.Value);
    }

    public void WriteOptionBool(bool? val) { WriteBool(val.HasValue); if (val.HasValue) WriteBool(val.Value); }
    public void WriteOptionI8(sbyte? val) { WriteBool(val.HasValue); if (val.HasValue) WriteI8(val.Value); }
    public void WriteOptionU8(byte? val) { WriteBool(val.HasValue); if (val.HasValue) WriteU8(val.Value); }
    public void WriteOptionI16(short? val) { WriteBool(val.HasValue); if (val.HasValue) WriteI16(val.Value); }
    public void WriteOptionU16(ushort? val) { WriteBool(val.HasValue); if (val.HasValue) WriteU16(val.Value); }
    public void WriteOptionI32(int? val) { WriteBool(val.HasValue); if (val.HasValue) WriteI32(val.Value); }
    public void WriteOptionU32(uint? val) { WriteBool(val.HasValue); if (val.HasValue) WriteU32(val.Value); }
    public void WriteOptionI64(long? val) { WriteBool(val.HasValue); if (val.HasValue) WriteI64(val.Value); }
    public void WriteOptionU64(ulong? val) { WriteBool(val.HasValue); if (val.HasValue) WriteU64(val.Value); }
    public void WriteOptionF32(float? val) { WriteBool(val.HasValue); if (val.HasValue) WriteF32(val.Value); }
    public void WriteOptionF64(double? val) { WriteBool(val.HasValue); if (val.HasValue) WriteF64(val.Value); }
    public void WriteOptionString(string? val) { WriteBool(val != null); if (val != null) WriteString(val); }
    public void WriteOptionBytes(byte[]? val) { WriteBool(val != null); if (val != null) WriteBytes(val); }
    public void WriteOptionDuration(TimeSpan? val) { WriteBool(val.HasValue); if (val.HasValue) WriteDuration(val.Value); }
    public void WriteOptionDateTime(DateTimeOffset? val) { WriteBool(val.HasValue); if (val.HasValue) WriteDateTime(val.Value); }
    public void WriteOptionGuid(Guid? val) { WriteBool(val.HasValue); if (val.HasValue) WriteGuid(val.Value); }

    public readonly byte[] ToArray() => _buf.Slice(0, _pos).ToArray();
}
