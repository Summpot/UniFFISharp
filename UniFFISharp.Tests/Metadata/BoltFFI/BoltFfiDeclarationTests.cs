using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiDeclarationTests
{
    [Fact]
    public void RecordAndVariantFieldsRecognizeTheSameAliasesAndTupleIndices()
    {
        const string fields = """
            [
              {"key":{"Named":{"parts":["db","id"],"source_spelling":"DB_id"}},"ty":"U64",
               "default":"42","default_value":"0","doc":"Identifier","docstring":"Ignored"},
              {"key":{"Name":"first_name"},"ty":"String","default_value":"\"\"","comment":"Name"},
              {"key":{"Index":2},"ty":"Bool","docstring":"Active"}
            ]
            """;
        var record = BoltFfiRecordDecl.FromJson(JsonNode.Parse(
            """{"doc":"","Encoded":{"comment":"Inner","fields":""" + fields + "}}"));
        Assert.Equal("Inner", record.DocComment);
        Assert.Equal(new[] { "DB_id", "first_name", "item_2" }, record.Fields.ConvertAll(f => f.Name));
        Assert.Equal(new[] { "Identifier", "Name", "Active" }, record.Fields.ConvertAll(f => f.DocComment));
        Assert.Equal(new[] { "42", "\"\"", null }, record.Fields.ConvertAll(f => f.DefaultValue));

        var en = BoltFfiEnumDecl.FromJson(JsonNode.Parse($$"""
            {"docstring":"Outer","role":"ErrorPayload","Data":{"doc":"Inner","variants":[
              {"payload":{"Struct":{{fields}}} },
              {"payload":{"Tuple":{{fields}}} },
              {"fields":{{fields}},"tag":5,"docstring":"Legacy"},
              {"payload":"Unit","fields":{{fields}}}
            ]} }
            """));
        Assert.Equal("Outer", en.DocComment);
        Assert.True(en.IsError);
        Assert.False(en.IsCStyle);
        foreach (var variant in en.Variants.GetRange(0, 3))
            Assert.Equivalent(record.Fields, variant.PayloadFields, strict: true);
        Assert.Equal(5, en.Variants[2].Discriminant);
        Assert.Equal("Legacy", en.Variants[2].DocComment);
        Assert.Empty(en.Variants[3].PayloadFields);
    }

    [Fact]
    public void MethodContainersPreserveProtocolLocationsAndSymbolPriorities()
    {
        const string method = """
            {"name":"lookup","target":{"symbol":"fallback","name":"lookup_symbol"},"comment":"Read",
             "callable":{"params":[{"name":"key","ty":"U64","default_value":"42","docstring":"Key"}],
              "execution":{"Asynchronous":{"PollHandle":{
                "poll":{"name":"tick"},"complete":"finish","free":"drop"
              } } } } }
            """;
        var cb = BoltFfiCallbackDecl.FromJson(JsonNode.Parse(
            """{"name":"sink","protocol":{"register":{"name":"register_sink"},"vtable":{"methods":[""" + method + "]}}}"));
        var cls = BoltFfiClassDecl.FromJson(JsonNode.Parse($$"""
            {"name":"reader","release":{"symbol":"drop_reader","name":"unused"},
             "initializers":[{{method}}],"methods":[{{method}}]}
            """));
        Assert.Equal("register_sink", cb.RegisterSymbol);
        Assert.Equal("boltffi_create_callback_sink", cb.CreateHandleSymbol);
        Assert.Equal("drop_reader", cls.ReleaseSymbol);
        foreach (var function in new[] { Assert.Single(cb.Methods), Assert.Single(cls.Initializers), Assert.Single(cls.Methods) })
        {
            Assert.Equal("lookup_symbol", function.Symbol);
            Assert.Equal("Read", function.DocComment);
            Assert.Equal("42", Assert.Single(function.Parameters).DefaultValue);
            Assert.Equal("Key", function.Parameters[0].DocComment);
            Assert.True(function.IsAsync);
            Assert.Equal("tick", function.AsyncPollSymbol);
            Assert.Equal("finish", function.AsyncCompleteSymbol);
            Assert.Empty(function.AsyncCancelSymbol);
            Assert.Equal("drop", function.AsyncFreeSymbol);
        }
    }

    [Fact]
    public void AsyncSymbolsFallBackAsAGroupAndStreamEntriesFallBackIndividually()
    {
        var f = BoltFfiFunctionDecl.FromJson(JsonNode.Parse("""
            {"symbol":"boltffi_lookup","callable":{"execution":{"Async":{},"PollHandle":{"free":"ignored"}}}}
            """));
        Assert.Equal("boltffi_async_lookup_poll", f.AsyncPollSymbol);
        Assert.Equal("boltffi_async_lookup_free", f.AsyncFreeSymbol);
        var stream = BoltFfiStreamDecl.FromJson(JsonNode.Parse("""
            {"name":"events","protocol":{"subscribe":"start","poll":{"name":"tick"},"wait":""}}
            """));
        Assert.Equal("start", stream.SubscribeSymbol);
        Assert.Equal("tick", stream.PollSymbol);
        Assert.Equal("boltffi_stream_events_wait", stream.WaitSymbol);
        Assert.Equal("boltffi_stream_events_pop_batch", stream.PopBatchSymbol);
    }
}
