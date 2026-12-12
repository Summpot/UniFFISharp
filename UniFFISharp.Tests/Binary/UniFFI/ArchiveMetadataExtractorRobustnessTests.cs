using System;
using System.Buffers.Binary;
using System.IO;
using static UniFFISharp.Tests.NativeObjectFixture;
using System.Text;
using Xunit;
using UniFFISharp.Generator.PeParser;

namespace UniFFISharp.Tests;

public class ArchiveMetadataExtractorRobustnessTests
{
    [Fact]
    public void TestNonArchiveReturnsEmpty()
    {
        byte[] dummy = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 };
        var list = ArchiveMetadataExtractor.ExtractAll(dummy);
        Assert.Empty(list);
    }

    [Fact]
    public void TestMalformedArchiveHeaderGracefullyHandled()
    {
        // Valid "!<arch>\n" magic + truncated/corrupt member header
        byte[] data = new byte[68];
        Encoding.ASCII.GetBytes("!<arch>\n").CopyTo(data, 0);
        // Put invalid size string
        Encoding.ASCII.GetBytes("/               ").CopyTo(data, 8);
        Encoding.ASCII.GetBytes("invalid   ").CopyTo(data, 56);

        var list = ArchiveMetadataExtractor.ExtractAll(data);
        Assert.Empty(list);
    }

    [Fact]
    public void TestLinkerMemberOversizedSymbolsCountGracefullyHandled()
    {
        // Valid "!<arch>\n" magic + member header stating size 100
        // but member body contains numSymbols = 0x3FFFFFFF (claims huge symbol count)
        byte[] data = new byte[8 + 60 + 100];
        Encoding.ASCII.GetBytes("!<arch>\n").CopyTo(data, 0);

        // Header: name="/" (16), mtime (12), uid (6), gid (6), mode (8), size "100       " (10), end "\x60\x0A" (2)
        Encoding.ASCII.GetBytes("/               ").CopyTo(data, 8);
        Encoding.ASCII.GetBytes("0           ").CopyTo(data, 24);
        Encoding.ASCII.GetBytes("0     ").CopyTo(data, 36);
        Encoding.ASCII.GetBytes("0     ").CopyTo(data, 42);
        Encoding.ASCII.GetBytes("0       ").CopyTo(data, 48);
        Encoding.ASCII.GetBytes("100       ").CopyTo(data, 56);
        data[66] = 0x60;
        data[67] = 0x0A;

        // Body: body starts at pos 68. Put numSymbols = 0x3FFFFFFF in Big Endian
        data[68] = 0x3F;
        data[69] = 0xFF;
        data[70] = 0xFF;
        data[71] = 0xFF;

        // Should return empty list safely without throwing OutOfMemoryException or IndexOutOfRangeException
        var list = ArchiveMetadataExtractor.ExtractAll(data);
        Assert.Empty(list);
    }

    [Fact]
    public void TestMaxArchiveSymbolsPropertyConfigurable()
    {
        int original = ArchiveMetadataExtractor.MaxArchiveSymbols;
        try
        {
            ArchiveMetadataExtractor.MaxArchiveSymbols = 500;
            Assert.Equal(500, ArchiveMetadataExtractor.MaxArchiveSymbols);
        }
        finally
        {
            ArchiveMetadataExtractor.MaxArchiveSymbols = original;
        }
    }

    private sealed class ShortReads(byte[] bytes) : MemoryStream(bytes)
    {
        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 3));
    }

    [Fact]
    public void BothReadersHandlePaddingBsdNamesAndShortReads()
    {
        byte[] bolt = Coff(BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}"""));
        byte[] uni = Coff(UniRecord("Widget"), "UNIFFI_META_WIDGET");
        byte[] bytes = Archive(("//", [1]), ("#1/5", [.. "a.obj"u8, .. bolt]), ("#1/5", [.. "b.obj"u8, .. uni]));
        using var stream = new ShortReads(bytes);
        Assert.True(ArchiveMetadataExtractor.IsArchive(stream));
        Assert.Equal(0, stream.Position);
        Assert.Equal("Widget", Assert.Single(Assert.Single(ArchiveMetadataExtractor.ExtractAll(stream)).Records).Name);
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(bytes));

        using var library = new BoltTestLibrary(bytes);
        string path = Path.ChangeExtension(library.LibraryPath, ".a");
        File.WriteAllBytes(path, bytes);
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(path));
        Assert.Single(PeMetadataExtractor.ExtractAll(path));
    }

    [Theory]
    [InlineData("coff-first")]
    [InlineData("coff-second")]
    [InlineData("bsd32")]
    [InlineData("bsd64")]
    [InlineData("bsd64-extended")]
    public void LinkerOffsetsSelectOnlyTheReferencedObject(string format)
    {
        byte[] first = Coff(UniRecord("First"), "UNIFFI_META_FIRST");
        byte[] second = Coff(UniRecord("Second"), "UNIFFI_META_SECOND");
        byte[] name = "UNIFFI_META_SECOND\0"u8.ToArray();
        (string Name, byte[] Data)[] Index(uint offset)
        {
            byte[] word = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(word, offset);
            byte size = (byte)(name.Length + 1);
            switch (format)
            {
                case "coff-first":
                    Array.Reverse(word);
                    return [("/", [0, 0, 0, 1, .. word, .. name])];
                case "coff-second":
                    return [("/", [0, 0, 0, 0]), ("/", [1, 0, 0, 0, .. word, 1, 0, 0, 0, 1, 0, .. name])];
                case "bsd32":
                    return [("__.SYMDEF", [8, 0, 0, 0, 0, 0, 0, 0, .. word, size, 0, 0, 0, 95, .. name])];
                case "bsd64":
                    return [("__.SYMDEF_64", [16, .. new byte[15], .. word, 0, 0, 0, 0, size, .. new byte[7], 95, .. name])];
                case "bsd64-extended":
                    return [("#1/12", [.. "__.SYMDEF_64"u8, 16, .. new byte[15], .. word, 0, 0, 0, 0, size, .. new byte[7], 95, .. name])];
                default: throw new ArgumentException(format);
            }
        }

        uint offset = (uint)Archive([.. Index(0), ("first.obj", first)]).Length;
        byte[] bytes = Archive([.. Index(offset), ("first.obj", first), ("second.obj", second)]);
        Assert.Equal("Second", Assert.Single(Assert.Single(ArchiveMetadataExtractor.ExtractAll(bytes)).Records).Name);
    }

    [Fact]
    public void TruncatedMemberDoesNotInvalidateEarlierMetadata()
    {
        byte[] obj = Coff(UniRecord("Intact"), "UNIFFI_META_INTACT");
        byte[] bytes = Archive(("good.obj", obj), ("short.obj", obj))[..^3];
        Assert.Equal("Intact", Assert.Single(Assert.Single(ArchiveMetadataExtractor.ExtractAll(bytes)).Records).Name);
    }

    [Theory]
    [InlineData("-60")]
    [InlineData("2147483647")]
    [InlineData("9999999999")]
    public void InvalidSizeCannotMoveTheReaderBackwardOrPastTheArchive(string size)
    {
        byte[] bytes = Archive(("bad", [1]), ("valid", [1]));
        Encoding.ASCII.GetBytes(size.PadRight(10), bytes.AsSpan(56));
        using var stream = new ShortReads(bytes);
        Assert.Empty(new ArchiveReader(stream).Members());
        Assert.Empty(ArchiveMetadataExtractor.ExtractAll(bytes));
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(bytes));
    }

    [Fact]
    public void InvalidExtendedNameCannotConsumeTheNextMember()
    {
        byte[] bytes = Archive(("#1/8", [1, 2]), ("valid", [1]));
        using var stream = new ShortReads(bytes);
        Assert.Empty(new ArchiveReader(stream).Members());
    }

    [Fact]
    public void SymbolsAreDeduplicatedAcrossMembersBeforeParsing()
    {
        const string broken = "UNIFFI_META_BROKEN";
        const string valid = "uniffi_meta_widget";
        byte[] bytes = Archive(
            ("broken.obj", Coff([2], broken)),
            ("repeat.obj", Coff(UniRecord("Ignored"), broken)),
            ("other.obj", Coff(UniRecord("AlsoIgnored"), "__imp_UNIFFI_META_OTHER")),
            ("ok.obj", Coff(UniRecord("Present"), valid)));
        var ci = Assert.Single(ArchiveMetadataExtractor.ExtractAll(bytes));
        Assert.Equal("Present", Assert.Single(ci.Records).Name);
        Assert.Equal(new[] { broken, broken, valid }, ci.AllExports);
        Assert.Collection(ci.DiscoveredSymbols,
            error => Assert.StartsWith($"{broken} (read ex", error),
            parsed => Assert.Equal($"{valid} (parsed RecordMetadata)", parsed));
    }
}
