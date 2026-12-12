using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UniFFISharp.Exceptions;
using UniFFISharp.Streams;
using Xunit;

namespace UniFFISharp.Tests;

public class BigEndianListTests
{
    private delegate void Write<T>(ref BigEndianStream stream, List<T>? values);
    private delegate List<T> Read<T>(ref BigEndianStream stream);

    [Fact]
    public void UInt8WireLayout() =>
        Check<byte>([0, 255], "00FF",
            static (ref BigEndianStream s, List<byte>? v) => s.WriteUInt8List(v),
            static (ref BigEndianStream s) => s.ReadUInt8List());

    [Fact]
    public void Int8WireLayout() =>
        Check<sbyte>([-128, 127], "807F",
            static (ref BigEndianStream s, List<sbyte>? v) => s.WriteInt8List(v),
            static (ref BigEndianStream s) => s.ReadInt8List());

    [Fact]
    public void UInt16WireLayout() =>
        Check<ushort>([0x1234, 0xABCD], "1234ABCD",
            static (ref BigEndianStream s, List<ushort>? v) => s.WriteUInt16List(v),
            static (ref BigEndianStream s) => s.ReadUInt16List());

    [Fact]
    public void Int16WireLayout() =>
        Check<short>([short.MinValue, -1], "8000FFFF",
            static (ref BigEndianStream s, List<short>? v) => s.WriteInt16List(v),
            static (ref BigEndianStream s) => s.ReadInt16List());

    [Fact]
    public void UInt32WireLayout() =>
        Check<uint>([0x10203040u, uint.MaxValue], "10203040FFFFFFFF",
            static (ref BigEndianStream s, List<uint>? v) => s.WriteUInt32List(v),
            static (ref BigEndianStream s) => s.ReadUInt32List());

    [Fact]
    public void Int32WireLayout() =>
        Check<int>([int.MinValue, -2], "80000000FFFFFFFE",
            static (ref BigEndianStream s, List<int>? v) => s.WriteInt32List(v),
            static (ref BigEndianStream s) => s.ReadInt32List());

    [Fact]
    public void UInt64WireLayout() =>
        Check<ulong>([0x0102030405060708UL, ulong.MaxValue], "0102030405060708FFFFFFFFFFFFFFFF",
            static (ref BigEndianStream s, List<ulong>? v) => s.WriteUInt64List(v),
            static (ref BigEndianStream s) => s.ReadUInt64List());

    [Fact]
    public void Int64WireLayout() =>
        Check<long>([long.MinValue, -1], "8000000000000000FFFFFFFFFFFFFFFF",
            static (ref BigEndianStream s, List<long>? v) => s.WriteInt64List(v),
            static (ref BigEndianStream s) => s.ReadInt64List());

    [Fact]
    public void Float32WireLayout() =>
        Check<float>([-0.0f, BitConverter.Int32BitsToSingle(0x7FC01234)], "800000007FC01234",
            static (ref BigEndianStream s, List<float>? v) => s.WriteFloat32List(v),
            static (ref BigEndianStream s) => s.ReadFloat32List());

    [Fact]
    public void Float64WireLayout() =>
        Check<double>([-0.0d, BitConverter.Int64BitsToDouble(0x7FF812345678ABCDL)], "80000000000000007FF812345678ABCD",
            static (ref BigEndianStream s, List<double>? v) => s.WriteFloat64List(v),
            static (ref BigEndianStream s) => s.ReadFloat64List());

    private static unsafe void Check<T>(List<T> values, string hex, Write<T> write, Read<T> read) where T : unmanaged
    {
        var expected = Convert.FromHexString("00000002" + hex + "0000000000000000");
        var buffer = new byte[expected.Length + 1];
        fixed (byte* p = buffer)
        {
            // Unaligned payload. Check the bits of NaNs and negative zero as well.
            var stream = new BigEndianStream(p + 1, expected.Length);
            write(ref stream, values);
            write(ref stream, null);
            write(ref stream, []);
            Assert.Equal(0, stream.Remaining);
            Assert.Equal(expected, buffer[1..]);
            stream.Position = 0;
            var decoded = read(ref stream);
            Assert.True(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values))
                .SequenceEqual(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(decoded))));
            Assert.Empty(read(ref stream));
            Assert.Empty(read(ref stream));
            Assert.Equal(0, stream.Remaining);

            // There is room for the prefix and only one of the two elements.
            var truncated = new BigEndianStream(p + 1, 4 + sizeof(T));
            try { write(ref truncated, values); Assert.Fail("Expected a short write"); }
            catch (StreamUnderflowException) { Assert.Equal(4, truncated.Position); }

            foreach (int count in new[] { -1, 2, int.MaxValue })
            {
                truncated.Position = 0;
                truncated.WriteInt32(count);
                truncated.Position = 0;
                try { read(ref truncated); Assert.Fail("Expected a corrupt count"); }
                catch (UniffiException ex)
                {
                    Assert.Equal($"Corrupt stream: sequence count {count} exceeds remaining buffer bytes {sizeof(T)}", ex.Message);
                    Assert.Equal(4, truncated.Position);
                }
            }
        }
    }
}
