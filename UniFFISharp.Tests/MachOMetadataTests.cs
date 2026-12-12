using System;
using System.Buffers.Binary;
using UniFFISharp.Generator.PeParser;
using Xunit;
using static UniFFISharp.Tests.NativeObjectFixture;

namespace UniFFISharp.Tests;

public class MachOMetadataTests
{
    private static byte[] Image(string name, bool little = true)
    {
        byte[] record = UniRecord(name);
        byte[] frame = BoltTestLibrary.Frame($$$$"""{"magic":"boltffi.bindings","package":{"name":{"parts":["{{{{name}}}}"]}}}""");
        byte[] strings = "\0_UNIFFI_META_RECORD\0"u8.ToArray();
        const int segment = 32;
        const int section = segment + 72;
        const int table = section + 2 * 80;
        const int symbol = table + 24;
        const int names = symbol + 16;
        int payload = names + strings.Length;
        int bolt = payload + record.Length;
        byte[] data = new byte[bolt + frame.Length];

        void Write(int offset, uint value, int bytes = 4)
        {
            for (int i = 0; i < bytes; i++)
                data[offset + (little ? i : bytes - i - 1)] = (byte)((ulong)value >> (8 * i));
        }

        Write(0, 0xfeedfacf);
        Write(16, 2);
        Write(20, symbol - segment);
        Write(segment, 0x19);
        Write(segment + 4, table - segment);
        "__DATA"u8.CopyTo(data.AsSpan(segment + 8));
        Write(segment + 64, 2);
        Write(section + 32, 0x1000, 8);
        Write(section + 40, (uint)record.Length, 8);
        Write(section + 48, (uint)payload);
        "__boltffi"u8.CopyTo(data.AsSpan(section + 80));
        Write(section + 80 + 40, (uint)frame.Length, 8);
        Write(section + 80 + 48, (uint)bolt);
        Write(table, 2);
        Write(table + 4, 24);
        Write(table + 8, symbol);
        Write(table + 12, 1);
        Write(table + 16, names);
        Write(table + 20, (uint)strings.Length);
        Write(symbol, 1);
        data[symbol + 5] = 1;
        Write(symbol + 8, 0x1000, 8);

        strings.CopyTo(data, names);
        record.CopyTo(data, payload);
        frame.CopyTo(data, bolt);
        return data;
    }

    private static void AssertNames(byte[] image, string expected)
    {
        var ci = Assert.Single(PeMetadataExtractor.ExtractAll(image));
        Assert.Equal(expected, Assert.Single(ci.Records).Name);
        Assert.Equal(expected, Assert.Single(BoltFfiMetadataExtractor.ExtractAll(image)).Package.PackageName);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothReadersHandleThinImagesAndArchiveMembers(bool little)
    {
        byte[] data = Image("plain", little);
        AssertNames(data, "plain");
        AssertNames(Archive(("thin.o", data)), "plain");
    }

    [Fact]
    public void BothReadersPreferArm64InUniversalImages()
    {
        byte[] intel = Image("intel"), arm = Image("arm");
        byte[] data = [.. new byte[48], .. intel, .. arm];
        void Write(int offset, int value) => BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(offset), value);
        Write(0, unchecked((int)0xcafebabe));
        Write(4, 2);
        Write(8, 0x01000007);
        Write(16, 48);
        Write(20, intel.Length);
        Write(28, 0x0100000c);
        Write(36, 48 + intel.Length);
        Write(40, arm.Length);
        AssertNames(data, "arm");

        Write(40, int.MaxValue);
        Assert.Empty(MachOMetadataExtractor.ExtractAll(data));
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(data));
    }

    [Fact]
    public void ASectionCannotExtendBeyondItsLoadCommand()
    {
        byte[] image = Image("invalid");
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(36), 72);
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(image));
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(Archive(("invalid.o", image))));
    }

    [Fact]
    public void OversizedCountsAndOffsetsAreRejectedBeforeIndexing()
    {
        byte[] image = Image("invalid");
        BinaryPrimitives.WriteUInt32LittleEndian(image.AsSpan(32 + 64), uint.MaxValue);
        Assert.Empty(MachOMetadataExtractor.ExtractAll(image));
        BinaryPrimitives.WriteUInt64LittleEndian(image.AsSpan(32 + 72 + 80 + 40), ulong.MaxValue);
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(image));
    }
}
