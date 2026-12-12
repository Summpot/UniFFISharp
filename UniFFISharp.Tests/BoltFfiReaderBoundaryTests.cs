using System;
using System.IO;
using System.Text;
using UniFFISharp.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiReaderBoundaryTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("λ𐐷")]
    public void OwnedBuffersUseTheSamePrefixAsWireReaders(string? text)
    {
        var bytes = text == null ? null : Encoding.UTF8.GetBytes(text);
        var buffer = FfiBuf.FromBytes(bytes);
        try
        {
            Assert.Equal((nuint)(4 + (bytes?.Length ?? 0)), buffer.len);
            Assert.Equal(buffer.len, buffer.cap);
            Assert.Equal((nuint)1, buffer.align);
            Assert.Equal(bytes ?? [], buffer.ToArray());
            Assert.Equal(text ?? "", buffer.ReadString());
            var reader = new WireReader(buffer);
            Assert.Equal(text ?? "", reader.ReadString());
            Assert.Equal(reader.Length, reader.Position);
        }
        finally
        {
            FfiBuf.Free(ref buffer);
        }
        Assert.Equal((nint)0, buffer.ptr);
        Assert.Equal((nuint)0, buffer.len);
        Assert.Empty(buffer.ToArray());
        Assert.Equal("", buffer.ReadString());
        FfiBuf.Free(ref buffer);
    }

    [Fact]
    public unsafe void ShortUnframedBuffersKeepTheLegacyRawFallback()
    {
        byte* bytes = stackalloc byte[3] { 65, 66, 67 };
        var buffer = new FfiBuf { ptr = (nint)bytes, len = 3, cap = 3, align = 1 };
        Assert.Equal("ABC", buffer.ReadString());
        Assert.Equal(new byte[] { 65, 66, 67 }, buffer.ToArray());
        Assert.Throws<EndOfStreamException>(() => new WireReader(buffer).ReadBytes());
        Assert.Throws<EndOfStreamException>(() => new WireReader(buffer).ReadString());
    }

    [Fact]
    public void APositiveCapacityLimitsEveryReadBeforeTheFirstByte()
    {
        var buffer = FfiBuf.FromBytes([65, 66, 67]);
        try
        {
            // The backing allocation is deliberately large enough even on
            // the old reader. Only the advertised capacity is inconsistent.
            buffer.cap = 3;
            Assert.Throws<EndOfStreamException>(() => new WireReader(buffer).Length);
            Assert.Throws<EndOfStreamException>(() => buffer.ReadString());
            Assert.Throws<EndOfStreamException>(() => buffer.ToArray());
        }
        finally { FfiBuf.Free(ref buffer); }
    }

    [Fact]
    public unsafe void AViewWithoutCapacityKeepsTheExistingPointerAndLengthContract()
    {
        byte* data = stackalloc byte[5] { 1, 0, 0, 0, 65 };
        var view = new FfiBuf { ptr = (nint)data, len = 5 };
        Assert.Equal("A", view.ReadString());
        Assert.Equal(new byte[] { 65 }, view.ToArray());
        Assert.Equal("A", new WireReader(view).ReadString());
        view.len = (nuint)int.MaxValue + 1;
        Assert.Throws<OverflowException>(() => new WireReader(view).Length);
        view.ptr = 0;
        Assert.Equal(0, new WireReader(view).Length);
    }

    [Fact]
    public void PayloadIsLimitedByDeclaredLengthEvenWhenTheAllocationIsLarger()
    {
        var buffer = FfiBuf.FromBytes([65, 66, 67, 68]);
        try
        {
            buffer.len = 5;
            Assert.Throws<EndOfStreamException>(() => buffer.ReadString());
            Assert.Throws<EndOfStreamException>(() => buffer.ToArray());
        }
        finally
        {
            FfiBuf.Free(ref buffer);
        }
    }

    [Fact]
    public void PayloadLengthIsCheckedAgainstRemainingBytes()
    {
        byte[] truncated = [0xff, 0xff, 0xff, 0x7f];
        Assert.Throws<EndOfStreamException>(() => new WireReader(truncated).ReadString());
        Assert.Throws<EndOfStreamException>(() => new WireReader(truncated).ReadBytes());
        Assert.Throws<OverflowException>(() => new WireReader(new byte[] { 255, 255, 255, 255 }).ReadBytes());
    }

    [Fact]
    public void BulkReadsConsumeOnlyTheElementsSpecifiedByTheirFormat()
    {
        byte[] data = [
            0, 0, 0, 0,
            2, 0, 0, 0, 1, 0, 2, 0,
            1, 0, 0, 0, 3, 0,
            4, 0, 5, 0, 6
        ];
        var reader = new WireReader(data);
        Assert.Empty(reader.ReadUnmanagedList<ushort>());
        Assert.Equal(new ushort[] { 1, 2 }, reader.ReadUnmanagedArray<ushort>());
        Assert.Equal(new ushort[] { 3 }, reader.ReadUnmanagedList<ushort>());
        Assert.Equal(new ushort[] { 4, 5 }, reader.ReadDirectList<ushort>());
        Assert.Equal(data.Length - 1, reader.Position);
        Assert.Empty(reader.ReadDirectList<ushort>());
        Assert.Equal(6, reader.ReadU8());
        Assert.Empty(reader.ReadDirectList<ushort>());
        Assert.Equal(data.Length, reader.Position);
    }

    [Fact]
    public void CollectionChecksUseTheMinimumWidthBeforeReadingElements()
    {
        byte[] header = [2, 0, 0, 0, 1];
        static int Unexpected(ref WireReader reader) => throw new InvalidOperationException();
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadList<int>(Unexpected));
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadArray<int>(Unexpected));
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadMap<int, int>(Unexpected, Unexpected));
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadUnmanagedList<ushort>());
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadUnmanagedArray<ushort>());
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadStringList());
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadStringArray());
        Assert.Throws<EndOfStreamException>(() => new WireReader(header).ReadSet(static (ref WireReader r) => r.ReadU8()));
        // A custom set codec may consume no bytes. Its capacity must not depend on unchecked input.
        var emptyElements = new WireReader(new byte[] { 1, 0, 0, 0 });
        Assert.Contains(7, emptyElements.ReadSet(static (ref WireReader _) => 7));
    }
}
