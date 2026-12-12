using System;
using System.Collections.Generic;
using System.IO;
using UniFFISharp.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Fact]
    public void ValueWireWriter_StackFastPath_ZeroAllocatesAndRoundTrips()
    {
        static byte[] EncodeSmallWithValueWriter()
        {
            Span<byte> stack = stackalloc byte[256];
            using var writer = new ValueWireWriter(stack);
            writer.WriteBool(true);
            writer.WriteI32(123456);
            writer.WriteF64(3.14159);
            writer.WriteString("hello-fast-wire");
            writer.WriteBytes(new byte[] { 1, 2, 3, 4 });
            return writer.WrittenSpan.ToArray();
        }

        // Warmup JIT
        _ = EncodeSmallWithValueWriter();

        byte[] emptyPayload = [];
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        Span<byte> stack = stackalloc byte[256];
        using (var writer = new ValueWireWriter(stack))
        {
            writer.WriteBool(true);
            writer.WriteI32(123456);
            writer.WriteF64(3.14159);
            writer.WriteString("hello-fast-wire");
            writer.WriteBytes(emptyPayload);
            Assert.True(writer.Length > 0);
            Assert.True(writer.RawBufferSpan.Length >= 256);
        }
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, allocAfter - allocBefore);

        // Verify parity with WireWriter across >256B payload triggering ArrayPool growth
        string largeStr = new string('x', 900);
        var smallList = new List<string> { "a", "bb", "ccc" };
        var set = new HashSet<string> { "k1", "k2" };

        var legacy = new WireWriter(64);
        legacy.WriteBool(true);
        legacy.WriteI32(-42);
        legacy.WriteString(largeStr);
        legacy.WriteList(smallList, (w, s) => w.WriteString(s));
        legacy.WriteSet(set, (w, s) => w.WriteString(s));

        Span<byte> growStack = stackalloc byte[64];
        using var vwriter = new ValueWireWriter(growStack);
        vwriter.WriteBool(true);
        vwriter.WriteI32(-42);
        vwriter.WriteString(largeStr);
        vwriter.WriteList(smallList, static (ref ValueWireWriter w, string s) => w.WriteString(s));
        vwriter.WriteSet(set, static (ref ValueWireWriter w, string s) => w.WriteString(s));

        Assert.Equal(legacy.ToArray(), vwriter.ToArray());

        var reader = new WireReader(vwriter.WrittenSpan);
        Assert.True(reader.ReadBool());
        Assert.Equal(-42, reader.ReadI32());
        Assert.Equal(largeStr, reader.ReadString());
        Assert.Equal(smallList, reader.ReadStringList());
        var readSet = reader.ReadSet(static (ref WireReader r) => r.ReadString());
        Assert.Equal(set, readSet);
    }

    [Fact]
    public void WireReader_SpecializedListAndArrayDecoders_WorkAndValidateCorruption()
    {
        var writer = new WireWriter();
        var strings = new List<string> { "alpha", "", "gamma-🚀" };
        var nums = new List<long> { 10L, -20L, 3000000000L };
        writer.WriteList(strings, (w, s) => w.WriteString(s));
        writer.WriteList(strings, (w, s) => w.WriteString(s));
        writer.WriteUnmanagedList(nums);

        var reader = new WireReader(writer.WrittenSpan);
        Assert.Equal(strings, reader.ReadStringList());
        Assert.Equal(strings.ToArray(), reader.ReadStringArray());
        Assert.Equal(nums.ToArray(), reader.ReadUnmanagedArray<long>());
        Assert.Equal(writer.Length, reader.Position);

        byte[] corruptCount = [0xFF, 0x00, 0x00, 0x00, 0x01];
        Assert.Throws<EndOfStreamException>(() =>
        {
            var corruptReader = new WireReader(corruptCount);
            _ = corruptReader.ReadStringList();
        });
        Assert.Throws<EndOfStreamException>(() =>
        {
            var corruptReader = new WireReader(corruptCount);
            _ = corruptReader.ReadStringArray();
        });
        Assert.Throws<EndOfStreamException>(() =>
        {
            var corruptReader = new WireReader(corruptCount);
            _ = corruptReader.ReadUnmanagedArray<long>();
        });
    }
}
