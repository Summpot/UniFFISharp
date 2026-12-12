using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace UniFFISharp.BoltFfi;

/// <summary>Encodes into borrowed spans. The caller owns storage, growth and the committed length.</summary>
internal static class WireEncoding
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static void Number<T>(Span<byte> destination, T value) where T : unmanaged
    {
        MemoryMarshal.Write(destination, in value);
        if (!BitConverter.IsLittleEndian) destination[..Unsafe.SizeOf<T>()].Reverse();
    }

    // A UTF-16 code unit requires at most three UTF-8 bytes, including replacement characters.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int StringCapacity(string? value) => checked(sizeof(uint) + (value?.Length ?? 0) * 3);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int WriteString(Span<byte> destination, string? value)
    {
        int count = string.IsNullOrEmpty(value) ? 0 : Encoding.UTF8.GetBytes(value, destination[sizeof(uint)..]);
        BinaryPrimitives.WriteUInt32LittleEndian(destination, (uint)count);
        return sizeof(uint) + count;
    }

    internal static int WriteBytes(Span<byte> destination, ReadOnlySpan<byte> bytes)
    {
        // A caller can pass a slice of the writer's storage, including the prefix area.
        bytes.CopyTo(destination[sizeof(uint)..]);
        BinaryPrimitives.WriteUInt32LittleEndian(destination, (uint)bytes.Length);
        return sizeof(uint) + bytes.Length;
    }

    internal static (long Seconds, int Nanos) Split(TimeSpan time) =>
        (time.Ticks / TimeSpan.TicksPerSecond, (int)((time.Ticks % TimeSpan.TicksPerSecond) * 100));

    internal static void WriteGuid(Span<byte> destination, Guid guid) =>
        guid.TryWriteBytes(destination, bigEndian: true, out _);

    // Direct lists preserve the unmanaged layout. They are not sequences of encoded numbers.
    internal static void CopyUnmanaged<T>(Span<byte> destination, IReadOnlyList<T> items, int count) where T : unmanaged
    {
        if (items is List<T> list)
        {
            MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(list)).CopyTo(destination);
        }
        else if (items is T[] array)
        {
            MemoryMarshal.AsBytes(array.AsSpan()).CopyTo(destination);
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                T value = items[i];
                MemoryMarshal.Write(destination[(i * Unsafe.SizeOf<T>())..], in value);
            }
        }
    }
}
