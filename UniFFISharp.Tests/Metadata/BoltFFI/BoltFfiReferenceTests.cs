using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiReferenceTests
{
    [Fact]
    public void ForwardReferencesAreScopedByKindAndCarryTheirWireLayout()
    {
        var decls = BoltFfiNativeBindings.FromJson(JsonNode.Parse("""
            {"decls":[
              {"Function":{"name":"read","callable":{
                "params":[{"ty":{"Map":{"key":{"Enum":0},"value":{"Vec":{"Optional":{"Record":0}}}}}},
                          {"ty":{"Callback":0}},{"ty":{"Class":0}}],
                "returns":{"ty":{"Record":"Payload"}},"error":{"Enum":0}
              }}},
              {"Class":{"id":0,"name":"reader","initializers":[{"callable":{
                "params":[{"ty":{"Callback":0}}],"error":{"Enum":0},"returns":{"ty":"I32"}
              }}],"methods":[{"callable":{"returns":{"ty":{"Enum":0}}}}]}},
              {"Enum":{"Data":{"id":0,"name":"state","variants":[
                {"name":"ok","fields":[{"key":"value","ty":{"Record":0}}]}
              ]}}},
              {"Record":{"Encoded":{"id":0,"name":"payload","fields":[{"key":"state","ty":{"Enum":0}}]}}},
              {"Callback":{"id":0,"name":"sink","methods":[{"callable":{
                "params":[{"ty":{"Record":0}}],"returns":{"Value":{"Enum":0}}
              }}]}},
              {"Stream":{"item":{"ty":{"Record":0}}}},
              {"Constant":{"type":{"Enum":"State"}}}
            ]}
            """)).Decls;
        var read = decls[0].Function!;
        var map = read.Parameters[0].Type;
        CheckEnum(map.KeyType!);
        CheckRecord(map.ValueType!.InnerType!.InnerType!);
        CheckRecord(read.ReturnType);
        CheckEnum(read.ErrorType!);
        Assert.Equal("Sink", read.Parameters[1].Type.CustomTypeName);
        Assert.Equal("Reader", read.Parameters[2].Type.CustomTypeName);

        var cls = decls[1].Class!;
        var init = Assert.Single(cls.Initializers);
        Assert.Equal(BoltFfiTypeKind.Class, init.ReturnType.Kind);
        Assert.Equal("Reader", init.ReturnType.CustomTypeName);
        Assert.Equal("Sink", Assert.Single(init.Parameters).Type.CustomTypeName);
        CheckEnum(init.ErrorType!);
        CheckEnum(Assert.Single(cls.Methods).ReturnType);
        CheckRecord(Assert.Single(Assert.Single(decls[2].Enum!.Variants).PayloadFields).Type);
        CheckEnum(Assert.Single(decls[3].Record!.Fields).Type);
        var callback = Assert.Single(decls[4].Callback!.Methods);
        CheckEnum(callback.ReturnType);
        CheckRecord(Assert.Single(callback.Parameters).Type);
        CheckRecord(decls[5].Stream!.ItemType);
        CheckEnum(decls[6].Constant!.Type);

        static void CheckRecord(BoltFfiType type)
        {
            Assert.Equal("Payload", type.CustomTypeName);
            Assert.False(type.IsDirectRecord);
        }

        static void CheckEnum(BoltFfiType type)
        {
            Assert.Equal("State", type.CustomTypeName);
            Assert.False(type.IsCStyleEnum);
        }
    }

    [Fact]
    public void LaterLayoutsWinForRepeatedNamesAndUnknownIdsRemainIntact()
    {
        var decls = BoltFfiNativeBindings.FromJson(JsonNode.Parse("""
            {"decls":[
              {"Record":{"Direct":{"id":0,"name":"row"}}},
              {"Record":{"id":1,"Encoded":{"name":"row"}}},
              {"Function":{"callable":{"params":[{"ty":{"Record":0}},{"ty":{"Record":1}},{"ty":{"Enum":1}}]}}}
            ]}
            """)).Decls;
        var args = decls[2].Function!.Parameters;
        foreach (var p in args.GetRange(0, 2))
        {
            Assert.Equal("Row", p.Type.CustomTypeName);
            Assert.False(p.Type.IsDirectRecord);
        }
        Assert.Equal("1", args[2].Type.CustomTypeName);
        Assert.True(args[2].Type.IsCStyleEnum);
    }
}
