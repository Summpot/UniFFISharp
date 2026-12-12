using System;
using System.Buffers.Binary;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.PeParser;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiMetadataExtractorTests
{
    [Fact]
    public void BoltFfiMetadataExtractor_DecodesFramedSectionBytes()
    {
        string sampleJson = @"
        {
            ""magic"": ""boltffi.bindings"",
            ""surface"": ""Native"",
            ""package"": { ""name"": { ""parts"": [""geo""] } },
            ""bindings"": {
                ""Native"": {
                    ""package"": { ""name"": { ""parts"": [""geo""] } },
                    ""decls"": []
                }
            }
        }";

        byte[] sectionBytes = BoltTestLibrary.Frame(sampleJson);
        var envelopes = BoltFfiMetadataExtractor.DecodeSectionBytes(sectionBytes);
        Assert.Single(envelopes);
        Assert.Equal("boltffi.bindings", envelopes[0].Magic);
        Assert.Equal("geo", envelopes[0].Package.PackageName);
    }

    [Theory]
    [InlineData(0UL)]
    [InlineData(1UL << 32)]
    [InlineData(ulong.MaxValue)]
    public void InvalidFrameLengthStopsParsingAtTheLastCompleteRecord(ulong invalidSize)
    {
        byte[] frame = BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}""");
        byte[] broken = BoltTestLibrary.Frame("");
        BinaryPrimitives.WriteUInt64LittleEndian(broken.AsSpan(8), invalidSize);
        byte[] section = [.. frame, .. broken, .. frame];

        Assert.Single(BoltFfiMetadataExtractor.DecodeSectionBytes(section));
    }

    [Fact]
    public void BadJsonDoesNotHideTheFollowingCompleteRecord()
    {
        byte[] frame = BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}""");
        byte[] section = [0, .. BoltTestLibrary.Frame("{"), .. frame, .. frame[..15]];
        Assert.Single(BoltFfiMetadataExtractor.DecodeSectionBytes(section));
    }

    [Fact]
    public void ExtractAll_ReadsCoffSectionAndGeneratesBindings()
    {
        const string json = """
            {"magic":"boltffi.bindings","package":{"name":{"parts":["test"]}},
             "bindings":{"Native":{"decls":[{"Record":{"Direct":{"name":{"parts":["point"]},"fields":[]}}}]}}}
            """;
        byte[] frame = BoltTestLibrary.Frame(json);
        using var library = new BoltTestLibrary(NativeObjectFixture.Coff(frame));
        var envelope = Assert.Single(BoltFfiMetadataExtractor.ExtractAll(library.LibraryPath));
        string code = BoltFfiCodeGenerator.Generate(envelope, "test_bolt.dll", "TestBolt");
        Assert.Contains("namespace TestBolt", code);
        Assert.Contains("public partial record struct Point", code);
    }

    [Fact]
    public void ExtractAll_PreservesRawJsonAndPackageOrderAcrossPadding()
    {
        const string first = """{"magic":"boltffi.bindings","package":{"name":{"parts":["a"]}},"version":"β"}""";
        const string last = """{"magic":"boltffi.bindings","package":{"name":{"parts":["b"]}}}""";
        using var library = new BoltTestLibrary([.. BoltTestLibrary.Frame(first), 0, 0, .. BoltTestLibrary.Frame(last)]);
        var envelopes = BoltFfiMetadataExtractor.ExtractAll(library.LibraryPath);
        Assert.Collection(envelopes,
            a => { Assert.Equal("a", a.Package.PackageName); Assert.Equal(first, a.RawJson); },
            b => { Assert.Equal("b", b.Package.PackageName); Assert.Equal(last, b.RawJson); });
    }

    [Fact]
    public void TruncatedOrOverflowingCoffSectionsDoNotReadAdjacentObjects()
    {
        byte[] valid = NativeObjectFixture.Coff(BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}"""));
        foreach (uint offset in new uint[] { (uint)valid.Length - 1, uint.MaxValue })
        {
            byte[] invalid = (byte[])valid.Clone();
            BinaryPrimitives.WriteUInt32LittleEndian(invalid.AsSpan(40), offset);
            Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(invalid));
            var archive = NativeObjectFixture.Archive(("bad.obj", invalid), ("good.obj", valid));
            Assert.Single(BoltFfiMetadataExtractor.ExtractAll(archive));
        }
    }

    [Fact]
    public void CoffStringTableNamesWorkInMemoryAndInArchives()
    {
        byte[] data = NativeObjectFixture.Coff(BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}"""));
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), (uint)data.Length);
        "/4\0\0\0\0\0\0"u8.CopyTo(data.AsSpan(20));
        byte[] coff = [.. data, 13, 0, 0, 0, .. ".BOLTFFI\0"u8];
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(coff));
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(NativeObjectFixture.Archive(("obj", coff))));
    }
}
