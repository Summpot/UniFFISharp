using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Fact]
    public void BoltFFI_CodeGenerator_EmitsValueWireWriter_Set_DecodeList_StaticAsyncLambdas_And_SuppressGCTransition()
    {
        string json = """
            {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
             "package":{"name":{"parts":["opt_crate"]}},
             "bindings":{"Native":{"decls":[
                {"Record":{"Encoded":{"name":{"parts":["item"]},"fields":[
                    {"key":{"Named":{"parts":["name"]}},"ty":"String","default":null,"doc":null}
                ],"doc":null}}},
                {"Class":{"name":{"parts":["engine"]},"initializers":[],"methods":[
                    {"name":{"parts":["tick"]},"symbol":{"name":"boltffi_engine_tick"},"callable":{"receiver":"Ref","params":[],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}},"error":"None","execution":"Synchronous"}}
                ],"release_symbol":{"name":"boltffi_engine_free"},"doc":null}},
                {"Function":{"name":{"parts":["fast_add"]},"symbol":{"name":"boltffi_fast_add"},"callable":{"receiver":null,"params":[{"name":{"parts":["a"]},"payload":{"Value":{"Direct":{"ty":"I64"}}}},{"name":{"parts":["b"]},"payload":{"Value":{"Direct":{"ty":"I64"}}}}],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}},"error":"None","execution":"Synchronous"}}},
                {"Function":{"name":{"parts":["normal_add"]},"symbol":{"name":"boltffi_normal_add"},"callable":{"receiver":null,"params":[],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}},"error":"None","execution":"Synchronous"}}},
                {"Function":{"name":{"parts":["send_collections"]},"symbol":{"name":"boltffi_send_collections"},"callable":{"receiver":null,"params":[
                    {"name":{"parts":["tags"]},"payload":{"Value":{"Encoded":{"ty":{"Set":"String"}}}}},
                    {"name":{"parts":["items"]},"payload":{"Value":{"Encoded":{"ty":{"Sequence":{"Record":"Item"}}}}}}
                ],"returns":{"plan":{"EncodedViaReturnSlot":{"ty":{"Sequence":{"Record":"Item"}}}}},"error":"None","execution":"Synchronous"}}},
                {"Function":{"name":{"parts":["fetch_str_async"]},"symbol":{"name":"boltffi_fetch_str_async"},"callable":{"receiver":null,"params":[{"name":{"parts":["input"]},"payload":{"Value":{"Encoded":{"ty":"String"}}}}],"returns":{"plan":{"EncodedViaReturnSlot":{"ty":"String"}}},"error":"None","execution":"Async"}}},
                {"Stream":{"name":{"parts":["events"]},"item":{"ty":"I32"},"protocol":{"subscribe":{"name":"boltffi_sub"},"pop_batch":{"name":"boltffi_pop"},"wait":{"name":"boltffi_wait"},"poll":{"name":"boltffi_poll"},"unsubscribe":{"name":"boltffi_unsub"},"free":{"name":"boltffi_sfree"}},"doc":null}}
             ]}}}
            """;
        var env = BoltFfiMetadataEnvelope.Parse(json)!;
        var methodConfigs = new Dictionary<string, MethodEmissionConfig>(StringComparer.OrdinalIgnoreCase)
        {
            ["FastAdd"] = new MethodEmissionConfig { EmitMethod = true, IsPartial = true, SuppressGCTransition = true },
            ["Engine.Tick"] = new MethodEmissionConfig { EmitMethod = true, IsPartial = false, SuppressGCTransition = true }
        };

        string source = BoltFfiCodeGenerator.Generate(env, "opt_crate.dll", "Opt.Ns", methodConfigs);

        GeneratedBindings.AssertCompiles(source, """
            namespace Opt.Ns;
            public static partial class OptCrateMethods
            {
                public static partial long FastAdd(long a, long b);
            }
            """);

        Assert.Contains("internal void Encode(ref ValueWireWriter writer)", source);
        Assert.Contains("internal void Encode(WireWriter writer)", source);
        Assert.Contains("WriteSet(", source);
        Assert.Contains("DecodeList(ref WireReader reader)", source);
        Assert.Contains("new ValueWireWriter(tags_stack)", source);
        Assert.Contains("RawBufferSpan", source);
        Assert.Contains("static (future, cbData, cb) =>", source);
        Assert.Contains("static (future, cancellationToken) =>", source);
        Assert.Contains("if (retBuf.ptr != 0) NativeMethods.boltffi_free_buf(retBuf);", source);
        Assert.Contains("reader.ReadUnmanagedArray<int>()", source);
        Assert.Contains("batchSize: 64", source);

        string normalized = source.ReplaceLineEndings("\n");
        Assert.Contains("[SuppressGCTransition]\n        [DllImport(NativeLib, EntryPoint = \"boltffi_fast_add\"", normalized);
        Assert.Contains("[SuppressGCTransition]\n        [DllImport(NativeLib, EntryPoint = \"boltffi_engine_tick\"", normalized);
        Assert.DoesNotContain("[SuppressGCTransition]\n        [DllImport(NativeLib, EntryPoint = \"boltffi_normal_add\"", normalized);
        Assert.DoesNotContain("[SuppressGCTransition]\n        [DllImport(NativeLib, EntryPoint = \"boltffi_engine_free\"", normalized);
    }
}
