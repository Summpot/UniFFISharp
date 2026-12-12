using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiValuePlanTests
{
    [Theory]
    [InlineData("""{"Direct":{"ty":"U32"}}""", BoltFfiTypeKind.UInt32)]
    [InlineData("""{"Encoded":{"ty":"String"}}""", BoltFfiTypeKind.String)]
    [InlineData("""{"Handle":{"target":{"Class":42}}}""", BoltFfiTypeKind.Class)]
    [InlineData("""{"Handle":{"target":{"Callback":"Observer"}}}""", BoltFfiTypeKind.Callback)]
    [InlineData("""{"ScalarOption":{"primitive":"Bool"}}""", BoltFfiTypeKind.Option, BoltFfiTypeKind.Bool)]
    [InlineData("""{"DirectOption":{"element":{"Record":7}}}""", BoltFfiTypeKind.Option, BoltFfiTypeKind.Record)]
    [InlineData("""{"EncodedOption":{"ty":"String"}}""", BoltFfiTypeKind.Option, BoltFfiTypeKind.String)]
    [InlineData("""{"DirectVec":{"element":"I32"}}""", BoltFfiTypeKind.Sequence, BoltFfiTypeKind.Int32, true)]
    [InlineData("""{"EncodedVec":{"ty":"String"}}""", BoltFfiTypeKind.Sequence, BoltFfiTypeKind.String)]
    public void ParameterPayloadsAcceptBothTagLocations(
        string json, BoltFfiTypeKind kind, BoltFfiTypeKind? inner = null, bool direct = false)
    {
        var flat = BoltFfiType.FromParamPlan(JsonNode.Parse(json));
        var nested = BoltFfiType.FromParamPayload(JsonNode.Parse($$"""{"Value":{{json}}}"""));
        Assert.Equal(kind, flat.Kind);
        Assert.Equal(inner, flat.InnerType?.Kind);
        Assert.Equal(direct, flat.IsDirectVec);
        Assert.Equivalent(flat, nested, strict: true);
    }

    [Theory]
    [InlineData("Direct", """{"ty":"F32"}""", BoltFfiTypeKind.Float32)]
    [InlineData("Encoded", """{"ty":"String"}""", BoltFfiTypeKind.String)]
    [InlineData("Handle", """{"target":{"Class":8}}""", BoltFfiTypeKind.Class)]
    [InlineData("DirectVec", """{"element":{"Record":1}}""", BoltFfiTypeKind.Sequence)]
    [InlineData("EncodedVec", """{"element":"String","ty":"Bool"}""", BoltFfiTypeKind.Sequence)]
    public void ReturnSlotsAndOutputPointersUseTheSameType(string tag, string value, BoltFfiTypeKind kind)
    {
        var parameter = BoltFfiType.FromParamPayload(JsonNode.Parse($$"""{"{{tag}}":{{value}}}"""));
        Assert.Equal(kind, parameter.Kind);
        foreach (var placement in new[] { "ViaReturnSlot", "ViaOutPointer" })
        {
            var plan = $$"""{"{{tag + placement}}":{{value}}}""";
            var json = """{"callable":{"returns":{"plan":""" + plan + "}}}";
            var result = BoltFfiFunctionDecl.FromJson(JsonNode.Parse(json)).ReturnType;
            Assert.Equivalent(parameter, result, strict: true);
        }
    }

    [Theory]
    [InlineData("""{"Handle":{"target":{"Class":9},"receive":"ByValue"}}""", true)]
    [InlineData("""{"Handle":{"target":{"Class":9},"receive":"ByRef"}}""", false)]
    [InlineData("""{"Handle":{"target":{"Class":9},"receive":"ByMutRef"}}""", false)]
    [InlineData("""{"Handle":{"target":{"Class":9},"receive":"Unknown"}}""", false)]
    [InlineData("""{"Handle":{"target":{"Class":9}}}""", false)]
    [InlineData("""{"Handle":{"target":{"Callback":9},"receive":"ByValue"}}""", false)]
    [InlineData("""{"Direct":"I32","Handle":{"target":{"Class":9},"receive":"ByValue"}}""", true)]
    [InlineData("""{"Value":{"Direct":"I32","Handle":{"target":{"Class":9},"receive":"ByValue"}}}""", false)]
    public void OnlyTheSelectedByValueClassTransfersOwnership(string payload, bool transfers)
    {
        var json = """{"callable":{"params":[{"payload":""" + payload + "}]}}";
        var parameter = Assert.Single(BoltFfiFunctionDecl.FromJson(JsonNode.Parse(json)).Parameters);
        Assert.Equal(transfers, parameter.TransfersClass);
    }

    [Fact]
    public void AmbiguousTagsKeepLegacyPrecedenceAndFallbacks()
    {
        const string tags = """{"Direct":"I32","Handle":{"target":{"Class":9}}}""";
        Assert.Equal(BoltFfiTypeKind.Class, BoltFfiType.FromParamPayload(JsonNode.Parse(tags)).Kind);
        Assert.Equal(BoltFfiTypeKind.Int32, BoltFfiType.FromParamPayload(JsonNode.Parse($$"""{"Value":{{tags}}}""")).Kind);
        Assert.Equal(BoltFfiTypeKind.Bytes, BoltFfiType.FromParamPayload(null).Kind);
        Assert.Equal(BoltFfiTypeKind.Int32, BoltFfiType.FromDirectValue(null).Kind);
        Assert.Equal(BoltFfiTypeKind.Void, BoltFfiType.FromJson(null).Kind);
        var function = BoltFfiFunctionDecl.FromJson(JsonNode.Parse("""
            {"callable":{"returns":{"plan":{"EncodedViaReturnSlot":"String","DirectViaOutPointer":"I32"}}}}
            """));
        Assert.Equal(BoltFfiTypeKind.String, function.ReturnType.Kind);
    }

    [Fact]
    public void BoltFfiModels_DirectVecAndReturnPlanParsing()
    {
        string funcJson = @"{
            ""id"": 15,
            ""name"": { ""parts"": [""transcode"", ""bytes""], ""source_spelling"": ""transcode_bytes"" },
            ""symbol"": { ""id"": 15, ""name"": ""boltffi_function_transcode_bytes"" },
            ""callable"": {
                ""params"": [
                    {
                        ""name"": { ""parts"": [""frame"", ""delays"", ""ms""], ""source_spelling"": ""frame_delays_ms"" },
                        ""payload"": { ""Value"": { ""DirectVec"": { ""element"": { ""Primitive"": ""U32"" } } } }
                    }
                ],
                ""returns"": {
                    ""plan"": { ""EncodedViaOutPointer"": { ""ty"": ""Bytes"" } }
                },
                ""error"": { ""EncodedViaReturnSlot"": { ""ty"": { ""Enum"": 25 } } }
            }
        }";

        var node = JsonNode.Parse(funcJson);
        var decl = BoltFfiFunctionDecl.FromJson(node);

        Assert.True(decl.HasError);
        Assert.Equal(BoltFfiTypeKind.Bytes, decl.ReturnType.Kind);
        Assert.Single(decl.Parameters);
        Assert.Equal(BoltFfiTypeKind.Sequence, decl.Parameters[0].Type.Kind);
        Assert.Equal(BoltFfiTypeKind.UInt32, decl.Parameters[0].Type.InnerType?.Kind);
        Assert.True(BoltFfiCoexistence.CanBind(decl));

        // Test ScalarOption
        string optionFuncJson = @"{
            ""id"": 16,
            ""name"": { ""parts"": [""layout"", ""can"", ""place""], ""source_spelling"": ""layout_can_place"" },
            ""symbol"": { ""id"": 16, ""name"": ""boltffi_function_layout_can_place"" },
            ""callable"": {
                ""params"": [
                    {
                        ""name"": { ""parts"": [""moving"", ""index""], ""source_spelling"": ""moving_index"" },
                        ""payload"": { ""Value"": { ""ScalarOption"": { ""primitive"": ""U32"" } } }
                    }
                ],
                ""returns"": { ""plan"": ""Void"" }
            }
        }";

        var optNode = JsonNode.Parse(optionFuncJson);
        var optDecl = BoltFfiFunctionDecl.FromJson(optNode);
        Assert.Single(optDecl.Parameters);
        Assert.Equal(BoltFfiTypeKind.Option, optDecl.Parameters[0].Type.Kind);
        Assert.Equal(BoltFfiTypeKind.UInt32, optDecl.Parameters[0].Type.InnerType?.Kind);
        Assert.True(BoltFfiCoexistence.CanBind(optDecl));
    }
}
