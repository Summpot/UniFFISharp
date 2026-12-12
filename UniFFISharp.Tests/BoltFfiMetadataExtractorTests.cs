using System;
using System.Buffers.Binary;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using UniFFISharp.Generator.PeParser;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiMetadataExtractorTests
{
    [Fact]
    public void MiniJson_ParsesBasicJson()
    {
        string json = @"
        {
            ""magic"": ""boltffi.bindings"",
            ""format"": { ""major"": 0, ""minor"": 1 },
            ""surface"": ""Native"",
            ""contract_hash"": 123456789,
            ""package"": {
                ""name"": { ""parts"": [""demo"", ""crate""] },
                ""version"": ""0.1.0""
            }
        }";

        var node = JsonNode.Parse(json);
        Assert.NotNull(node);
        Assert.Equal("boltffi.bindings", node["magic"]?.AsString());
        Assert.Equal(0, node["format"]?["major"]?.AsInt64());
        Assert.Equal(1, node["format"]?["minor"]?.AsInt64());
        Assert.Equal("Native", node["surface"]?.AsString());
        Assert.Equal("0.1.0", node["package"]?["version"]?.AsString());

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);
        Assert.True(env!.IsValid);
        Assert.Equal("DemoCrate", env.Package.Name.ToPascalCase());
        Assert.Equal("demo_crate", env.Package.PackageName);
    }

    [Fact]
    public void BoltFfiMetadataEnvelope_ParsesRecordsAndFunctions()
    {
        string json = @"
        {
            ""magic"": ""boltffi.bindings"",
            ""format"": { ""major"": 0, ""minor"": 1 },
            ""surface"": ""Native"",
            ""package"": {
                ""name"": { ""parts"": [""math""] }
            },
            ""bindings"": {
                ""Native"": {
                    ""package"": {
                        ""name"": { ""parts"": [""math""] }
                    },
                    ""decls"": [
                        {
                            ""Record"": {
                                ""Direct"": {
                                    ""name"": { ""parts"": [""point""] },
                                    ""fields"": [
                                        { ""key"": { ""Name"": ""x"" }, ""ty"": { ""Primitive"": ""F64"" } },
                                        { ""key"": { ""Name"": ""y"" }, ""ty"": { ""Primitive"": ""F64"" } }
                                    ]
                                }
                            }
                        },
                        {
                            ""Function"": {
                                ""name"": { ""parts"": [""add"", ""points""] },
                                ""symbol"": ""boltffi_function_math_add_points"",
                                ""callable"": {
                                    ""execution"": ""Sync"",
                                    ""returns"": {
                                        ""plan"": {
                                            ""DirectViaReturnSlot"": {
                                                ""Record"": ""Point""
                                            }
                                        }
                                    },
                                    ""params"": [
                                        {
                                            ""name"": { ""parts"": [""a""] },
                                            ""plan"": {
                                                ""Direct"": { ""Record"": ""Point"" }
                                            }
                                        },
                                        {
                                            ""name"": { ""parts"": [""b""] },
                                            ""plan"": {
                                                ""Direct"": { ""Record"": ""Point"" }
                                            }
                                        }
                                    ]
                                }
                            }
                        }
                    ]
                }
            }
        }";

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);
        Assert.True(env!.IsValid);
        Assert.Equal("math", env.Package.PackageName);

        var native = env.Bindings.Native;
        Assert.NotNull(native);
        Assert.Equal(2, native!.Decls.Count);

        var recordDecl = native.Decls[0];
        Assert.Equal(BoltFfiDeclKind.Record, recordDecl.Kind);
        Assert.NotNull(recordDecl.Record);
        Assert.True(recordDecl.Record!.IsDirect);
        Assert.Equal("Point", recordDecl.Record.Name.ToPascalCase());
        Assert.Equal(2, recordDecl.Record.Fields.Count);
        Assert.Equal("x", recordDecl.Record.Fields[0].Name);
        Assert.Equal(BoltFfiTypeKind.Float64, recordDecl.Record.Fields[0].Type.Kind);

        var funcDecl = native.Decls[1];
        Assert.Equal(BoltFfiDeclKind.Function, funcDecl.Kind);
        Assert.NotNull(funcDecl.Function);
        Assert.Equal("AddPoints", funcDecl.Function!.Name.ToPascalCase());
        Assert.Equal("boltffi_function_math_add_points", funcDecl.Function.Symbol);
        Assert.False(funcDecl.Function.IsAsync);
        Assert.Equal(2, funcDecl.Function.Parameters.Count);
        Assert.Equal("a", funcDecl.Function.Parameters[0].Name);
        Assert.Equal("b", funcDecl.Function.Parameters[1].Name);
    }

    [Fact]
    public void NestedExtensionDataDoesNotUseTheUniFfiTypeDepthLimit()
    {
        const int depth = 160;
        var json = """{"magic":"boltffi.bindings","extension":""" +
            new string('[', depth) + "123" + new string(']', depth) + "}";
        var result = BoltFfiMetadataEnvelope.Parse(json);
        Assert.Equal(json, result?.RawJson);
        var nested = JsonNode.Parse(json)["extension"];
        for (int i = 0; i < depth; i++) nested = nested?[0];
        Assert.Equal(123, nested?.AsInt64());
    }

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
