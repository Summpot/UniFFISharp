using System;
using System.Collections.Generic;
using UniFFISharp.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiWireFormatTests
{
    private static readonly TimeSpan Interval = TimeSpan.FromTicks(30_023_456);
    private static readonly DateTimeOffset Instant = DateTimeOffset.UnixEpoch.AddTicks(101_234_567).ToOffset(TimeSpan.FromMinutes(330));
    private static readonly Guid Id = Guid.Parse("00112233-4455-6677-8899-aabbccddeeff");

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(256)]
    public void BothWritersMatchFixedWireBytesAndReader(int capacity)
    {
        // Little-endian numbers, byte lengths, seconds/nanoseconds, network-order GUID and option flags.
        byte[] expected = Convert.FromHexString(
            "01D6FE2EFB8291AB07F9FF67452391C8C5F079B78FFFFF1032547698BADCFE" +
            "00000080000000000000F83FF7FFFFFFFFFFFFFF2300000000000000" +
            "09000000CEBBE4B8ADF09090B700000000" +
            "030000000080FF00000000" +
            "030000000000000080CA23000A00000000000000BCCC5B07" +
            "00112233445566778899AABBCCDDEEFF" +
            "000134120100000000");
        var heap = new WireWriter(capacity);
        var stack = new ValueWireWriter(stackalloc byte[capacity]);
        try
        {
            Write(heap);
            Write(ref stack);
            Assert.Equal(expected, heap.ToArray());
            Assert.Equal(expected, stack.ToArray());
            Assert.Equal(expected.Length, heap.Length);
            Assert.Equal(expected.Length, stack.Length);
        }
        finally
        {
            stack.Dispose();
        }

        var reader = new WireReader(expected);
        Assert.True(reader.ReadBool());
        Assert.Equal(-42, reader.ReadI8());
        Assert.Equal(254, reader.ReadU8());
        Assert.Equal(-1234, reader.ReadI16());
        Assert.Equal(0x9182, reader.ReadU16());
        Assert.Equal(-456789, reader.ReadI32());
        Assert.Equal(0x91234567U, reader.ReadU32());
        Assert.Equal(-123456789101112L, reader.ReadI64());
        Assert.Equal(0xFEDCBA9876543210UL, reader.ReadU64());
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(reader.ReadF32()));
        Assert.Equal(1.5, reader.ReadF64());
        Assert.Equal((nint)(-9), reader.ReadNInt());
        Assert.Equal((nuint)35, reader.ReadNUInt());
        Assert.Equal("λ中𐐷", reader.ReadString());
        Assert.Equal("", reader.ReadString());
        Assert.Equal(new byte[] { 0, 128, 255 }, reader.ReadBytes());
        Assert.Empty(reader.ReadBytes());
        Assert.Equal(Interval, reader.ReadDuration());
        Assert.Equal(Instant, reader.ReadDateTime());
        Assert.Equal(Id, reader.ReadGuid());
        Assert.Null(reader.ReadOptionU16());
        Assert.Equal((ushort)0x1234, reader.ReadOptionU16());
        Assert.Equal("", reader.ReadOptionString());
        Assert.Equal(reader.Length, reader.Position);
    }

    private static void Write(WireWriter writer)
    {
        writer.WriteBool(true);
        writer.WriteI8(-42);
        writer.WriteU8(254);
        writer.WriteI16(-1234);
        writer.WriteU16(0x9182);
        writer.WriteI32(-456789);
        writer.WriteU32(0x91234567);
        writer.WriteI64(-123456789101112);
        writer.WriteU64(0xFEDCBA9876543210);
        writer.WriteF32(-0.0f);
        writer.WriteF64(1.5);
        writer.WriteNInt(-9);
        writer.WriteNUInt(35);
        writer.WriteString("λ中𐐷");
        writer.WriteString(null);
        writer.WriteBytes(new byte[] { 0, 128, 255 });
        writer.WriteBytes(null);
        writer.WriteDuration(Interval);
        writer.WriteDateTime(Instant);
        writer.WriteGuid(Id);
        writer.WriteOptionU16(null);
        writer.WriteOptionU16(0x1234);
        writer.WriteOptionString("");
    }

    private static void Write(ref ValueWireWriter writer)
    {
        writer.WriteBool(true);
        writer.WriteI8(-42);
        writer.WriteU8(254);
        writer.WriteI16(-1234);
        writer.WriteU16(0x9182);
        writer.WriteI32(-456789);
        writer.WriteU32(0x91234567);
        writer.WriteI64(-123456789101112);
        writer.WriteU64(0xFEDCBA9876543210);
        writer.WriteF32(-0.0f);
        writer.WriteF64(1.5);
        writer.WriteNInt(-9);
        writer.WriteNUInt(35);
        writer.WriteString("λ中𐐷");
        writer.WriteString(null);
        writer.WriteBytes(new byte[] { 0, 128, 255 });
        writer.WriteBytes(null);
        writer.WriteDuration(Interval);
        writer.WriteDateTime(Instant);
        writer.WriteGuid(Id);
        writer.WriteOptionU16(null);
        writer.WriteOptionU16(0x1234);
        writer.WriteOptionString("");
    }

    [Fact]
    public void BytesCanUseTheWritersStorageAsInput()
    {
        Span<byte> memory = stackalloc byte[32];
        var writer = new ValueWireWriter(memory);
        try
        {
            new byte[] { 9, 8, 7, 6 }.CopyTo(memory);
            writer.WriteBytes(memory[..4]);
            Assert.Equal(new byte[] { 4, 0, 0, 0, 9, 8, 7, 6 }, writer.ToArray());

            writer.WriteBytes(new byte[2048]);
            while (writer.Length < writer.RawBufferSpan.Length / 2) writer.WriteU8(8);
            var previous = writer.ToArray();
            writer.WriteBytes(writer.WrittenSpan);
            var copy = new WireReader(writer.WrittenSpan[previous.Length..]);
            Assert.Equal(previous, copy.ReadBytes());
        }
        finally
        {
            writer.Dispose();
        }
    }

    [Fact]
    public void DirectVectorsPreserveNativeLayoutForAllListPathsAfterGrowth()
    {
        int[] values = [1, -123456, int.MinValue];
        var prefix = new string('中', 32_000);
        var heap = WireWriter.Rent();
        var stack = new ValueWireWriter(stackalloc byte[8]);
        try
        {
            heap.WriteString(prefix);
            stack.WriteString(prefix);
            IReadOnlyList<int>[] vectors = [values, new List<int>(values), Array.AsReadOnly(values), Array.Empty<int>()];
            foreach (var vector in vectors)
            {
                heap.WriteUnmanagedList(vector);
                stack.WriteUnmanagedList(vector);
            }
            heap.WriteUnmanagedList<int>(null);
            stack.WriteUnmanagedList<int>(null);
            Assert.Equal(heap.ToArray(), stack.ToArray());
            var reader = new WireReader(stack.WrittenSpan);
            Assert.Equal(prefix, reader.ReadString());
            foreach (var vector in vectors)
                Assert.Equal(vector, reader.ReadUnmanagedList<int>());
            Assert.Empty(reader.ReadUnmanagedList<int>());
            Assert.Equal(reader.Length, reader.Position);
        }
        finally
        {
            WireWriter.Return(heap);
            stack.Dispose();
        }
    }
}
