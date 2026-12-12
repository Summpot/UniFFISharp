using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UniFFISharp.BoltFfi;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiStreamBindingTests
{
    private static BoltFfiMetadataEnvelope Library(string declarations) =>
        BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"demo"},"bindings":{"Native":{"decls":[
            """ + declarations + "]}}}")!;

    private static string Generate(BoltFfiMetadataEnvelope library) =>
        BoltFfiCodeGenerator.Generate(library, "demo.dll", "Demo");

    [Fact]
    public void ResolveStreamOwnerAndItemInSeparateIdSpacesBeforeEmission()
    {
        var library = Library("""
            {"Stream":{"name":"points","owner":0,"item":{"Direct":{"ty":{"Record":0},"size":4}}}},
            {"Stream":{"name":"notes","owner":0,"item":{"Encoded":{"ty":{"Record":1},"shape":"Buffer"}}}},
            {"Stream":{"name":"states","owner":null,"item":{"Direct":{"ty":{"Enum":0},"size":4}}}},
            {"Stream":{"name":"legacy","item":{"ty":"I32"}}},
            {"Record":{"Direct":{"id":0,"name":"point","fields":[{"key":"x","ty":"I32"}]}}},
            {"Record":{"Encoded":{"id":1,"name":"note","fields":[{"key":"text","ty":"String"}]}}},
            {"Enum":{"CStyle":{"id":0,"name":"state","variants":[{"name":"idle"}]}}},
            {"Class":{"id":0,"name":"feed","release_symbol":"release_feed"}}
            """);
        var streams = library.Bindings.Native!.Decls.Take(4).Select(d => d.Stream!).ToArray();
        Assert.Equal(["Point", "Note", "State", ""], streams.Select(s => s.ItemType.CustomTypeName));
        Assert.False(streams[1].ItemType.IsDirectRecord);
        var assembly = GeneratedBindings.Compile(Generate(library));
        Type Type(string name) => assembly.GetType("Demo." + name, true)!;
        MethodInfo Import(string name) => Type("NativeMethods").GetMethod("boltffi_stream_" + name,
            BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var (owner, name, item) in new[]
        {
            ("Feed", "Points", "Point"), ("IFeed", "Notes", "Note"), ("DemoMethods", "States", "State")
        })
            Assert.Equal(typeof(IAsyncEnumerable<>).MakeGenericType(Type(item)), Type(owner).GetMethod(name)!.ReturnType);

        Assert.Null(Type("DemoMethods").GetMethod("Points"));
        Assert.Equal(typeof(ulong), Assert.Single(Import("points_subscribe").GetParameters()).ParameterType);
        Assert.Empty(Import("states_subscribe").GetParameters());
        foreach (string name in new[] { "points", "states" })
        {
            var pop = Import(name + "_pop_batch");
            Assert.Equal(typeof(nuint), pop.ReturnType);
            Assert.Equal([typeof(ulong), typeof(nint), typeof(nuint)], pop.GetParameters().Select(p => p.ParameterType));
        }
        foreach (string name in new[] { "notes", "legacy" })
        {
            var pop = Import(name + "_pop_batch");
            Assert.Equal(typeof(FfiBuf), pop.ReturnType);
            Assert.Equal([typeof(ulong), typeof(nuint)], pop.GetParameters().Select(p => p.ParameterType));
        }
    }

    [Theory]
    [InlineData("direct", 2, 0, 2)]
    [InlineData("overflow", 1, 0, -1)]
    [InlineData("wrong-width", 0, 0, -1)]
    [InlineData("missing-width", 0, 0, -1)]
    [InlineData("reference", 0, 0, -1)]
    [InlineData("encoded", 2, 2, 1)]
    [InlineData("truncated", 1, 1, -1)]
    public async Task PlansUseTheDeclaredStorageAndKeepOnlyTheSubscriptionAlive(
        string mode, int pops, int buffers, int count)
    {
        string direct = mode switch
        {
            "wrong-width" => """{"ty":"I32","size":8}""",
            "missing-width" => """{"ty":"I32"}""",
            "reference" => """{"ty":"String","size":8}""",
            _ => """{"ty":{"Primitive":"I32"},"size":4}"""
        };
        var library = Library("""
            {"Class":{"id":0,"name":"feed","release_symbol":"release_feed"}},
            {"Stream":{"name":"values","owner":0,"item":{"Direct":PLAN}}},
            {"Stream":{"name":"lines","owner":0,"item":{"Encoded":{"ty":"String","shape":"Buffer"}}}}
            """.Replace("PLAN", direct));
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(Generate(library), 12), Native);
        var run = assembly.GetType("Demo.NativeMethods", true)!.GetMethod("Run")!;
        int[] values = await (Task<int[]>)run.Invoke(null, [mode])!;
        Assert.Equal([pops, buffers, count, 1, 1, 1], values);
    }

    private const string Native = """
        using System;
        using System.IO;
        using System.Runtime.InteropServices;
        using System.Threading.Tasks;
        using UniFFISharp.BoltFfi;
        namespace Demo;

        internal static partial class NativeMethods
        {
            private static readonly Feed feed = new(42, true);
            private static int releases, pops, unsubscribed, freed, buffers;
            private static string mode = "";

            internal static void release_feed(nint handle) => releases++;
            internal static ulong boltffi_stream_values_subscribe(ulong receiver)
            {
                feed.Dispose();
                if (releases != 0 || receiver != 42) throw new Exception("Unprotected receiver");
                return 73;
            }
            internal static unsafe nuint boltffi_stream_values_pop_batch(ulong sub, nint target, nuint max)
            {
                if (releases != 1 || sub != 73 || max != 64 || target == 0) throw new Exception("Wrong batch");
                if (++pops > 1) return 0;
                if (mode == "overflow") return max + 1;
                var items = new Span<int>((void*)target, 2);
                items[0] = 8;
                items[1] = 9;
                return 2;
            }
            internal static int boltffi_stream_values_wait(ulong sub, uint timeout) => -1;
            internal static void boltffi_stream_values_unsubscribe(ulong sub) => unsubscribed++;
            internal static void boltffi_stream_values_free(ulong sub) => freed++;

            internal static ulong boltffi_stream_lines_subscribe(ulong receiver) => boltffi_stream_values_subscribe(receiver);
            internal static FfiBuf boltffi_stream_lines_pop_batch(ulong sub, nuint max)
            {
                if (releases != 1 || sub != 73 || max != 64) throw new Exception("Wrong batch");
                var buf = FfiBuf.FromBytes([1, 0, 0, 0, 65]);
                Marshal.WriteInt32(buf.ptr, 1);
                if (++pops > 1) buf.len = 0;
                else if (mode == "truncated") buf.len = 8;
                return buf;
            }
            internal static void boltffi_free_buf(FfiBuf buf) { buffers++; FfiBuf.Free(ref buf); }
            internal static int boltffi_stream_lines_wait(ulong sub, uint timeout) => -1;
            internal static void boltffi_stream_lines_unsubscribe(ulong sub) => unsubscribed++;
            internal static void boltffi_stream_lines_free(ulong sub) => freed++;

            public static async Task<int[]> Run(string scenario)
            {
                mode = scenario;
                int count = 0;
                try
                {
                    if (mode is "encoded" or "truncated")
                    {
                        await foreach (string line in feed.Lines())
                            if (++count != 1 || line != "A") throw new Exception("Wrong line");
                    }
                    else
                    {
                        await foreach (var item in feed.Values())
                            if (!Equals(item, 8 + count++)) throw new Exception("Wrong item");
                    }
                }
                catch (InvalidDataException) when (mode is "overflow" or "wrong-width" or "missing-width" or "reference") { count = -1; }
                catch (EndOfStreamException) when (mode == "truncated") { count = -1; }
                return [pops, buffers, count, releases, unsubscribed, freed];
            }
        }
        """;
}
