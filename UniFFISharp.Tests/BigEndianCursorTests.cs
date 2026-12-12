using System;
using UniFFISharp.Exceptions;
using UniFFISharp.Streams;
using UniFFISharp.Types;
using Xunit;

namespace UniFFISharp.Tests;

public class BigEndianCursorTests
{
    [Fact]
    public unsafe void ConstructorsKeepTheirParameterNamesAndValidateLengthFirst()
    {
        Assert.Throws<ArgumentOutOfRangeException>("length", () => { _ = RustBuffer.MemoryStream(0, -1); });
        Assert.Throws<ArgumentOutOfRangeException>("length", () => { _ = new BigEndianStream((byte*)0, -1); });
        Assert.Throws<ArgumentException>("data", () => { _ = RustBuffer.MemoryStream(0, 1); });
        Assert.Throws<ArgumentException>("data", () => { _ = new BigEndianStream((nint)0, 1); });
        Assert.Throws<ArgumentException>("ptr", () => { _ = new BigEndianStream((byte*)0, 1); });
        Assert.Equal(0, RustBuffer.MemoryStream(0, 0).Remaining);
    }

    [Fact]
    public unsafe void InvalidRangesAreRejectedBeforeConsultingStreamCapacity()
    {
        var stream = new BigEndianStream((byte*)0, 0);
        byte[] one = [42];
        foreach (var (offset, count) in new[] { (0, -1), (-1, 0), (2, 0), (1, int.MaxValue), (int.MaxValue, 1) })
        {
            try { stream.WriteBytes(one, offset, count); Assert.Fail("Invalid array slice"); }
            catch (ArgumentOutOfRangeException) { Assert.Equal(0, stream.Position); }
        }
        stream.WriteBytes(one, 1, 0);
        stream.WriteBytes(null!);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public unsafe void ScalarAndStringFailuresLeaveTheCursorOnTheLastCompletedValue()
    {
        byte* bytes = stackalloc byte[8];
        var stream = new BigEndianStream(bytes, 8);
        stream.WriteUInt8(0x12);
        stream.WriteInt16(-2);
        stream.WriteFloat32(-0.0f);
        try { stream.WriteUInt16(1); Assert.Fail("Short write"); }
        catch (StreamUnderflowException) { Assert.Equal(7, stream.Position); }
        stream.Position = 0;
        Assert.Equal(0x12, stream.ReadUInt8());
        Assert.Equal(-2, stream.ReadInt16());
        Assert.Equal(int.MinValue, BitConverter.SingleToInt32Bits(stream.ReadFloat32()));
        try { stream.ReadInt64(); Assert.Fail("Short read"); }
        catch (StreamUnderflowException) { Assert.Equal(7, stream.Position); }
        stream.Position = 1;
        try { stream.WriteString("λxλ"); Assert.Fail("Short UTF-8 write"); }
        catch (StreamUnderflowException) { Assert.Equal(1, stream.Position); }
        stream.WriteString("λx");
        Assert.Equal(0, stream.Remaining);
        stream.Position = 1;
        Assert.Equal("λx", stream.ReadString());
        Assert.False(stream.HasRemaining());
    }
}
