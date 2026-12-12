using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiMetadataExtractorTests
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
}
