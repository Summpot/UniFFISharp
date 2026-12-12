using System;
using System.Runtime.InteropServices;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiCallbackTransferTests
{
    private static BoltFfiParamDecl Callback(string name) => new()
    {
        Name = name, Type = new() { Kind = BoltFfiTypeKind.Callback, CustomTypeName = "Sink" }
    };

    private static string Source()
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Function":{"name":"send","symbol":"send","callable":{"params":[]}}},
              {"Function":{"name":"defer","symbol":"defer","callable":{"execution":"Async","params":[]}}},
              {"Function":{"name":"pair","symbol":"pair","callable":{"params":[]}}},
              {"Class":{"name":"session","release_symbol":"release_session","initializers":[
                {"name":"new","symbol":"new_session","callable":{"params":[]}}]}},
              {"Callback":{"name":"sink","methods":[]}}
            ]}}}
            """)!;
        var decls = library.Bindings.Native!.Decls;
        decls[0].Function!.Parameters.Add(Callback("sink"));
        decls[1].Function!.Parameters.Add(Callback("sink"));
        decls[2].Function!.Parameters.Add(Callback("first"));
        decls[2].Function!.Parameters.Add(Callback("second"));
        decls[3].Class!.Initializers[0].Parameters.Add(Callback("sink"));
        decls[4].Callback!.RegisterSymbol = decls[4].Callback!.CreateHandleSymbol = "";
        return BoltFfiCodeGenerator.Generate(library, "missing.dll", "Demo");
    }

    [Theory]
    [InlineData("function")]
    [InlineData("constructor")]
    [InlineData("future")]
    [InlineData("pair")]
    [InlineData("disposed")]
    public void InvocationFailureDoesNotKeepManagedTargetsAlive(string scenario)
    {
        var assembly = GeneratedBindings.Compile(Source(), """
            using System;
            namespace Demo;
            public sealed class Probe : ISink
            {
                public static WeakReference Run(string scenario)
                {
                    var sink = new Probe();
                    using var second = (SinkProxy)SinkBridge.Wrap(SinkBridge.Create(sink));
                    if (scenario == "disposed") second.Dispose();
                    try
                    {
                        switch (scenario)
                        {
                            case "constructor": _ = new Session(sink); break;
                            case "future": _ = JobsMethods.DeferAsync(sink); break;
                            case "pair": case "disposed": JobsMethods.Pair(sink, second); break;
                            default: JobsMethods.Send(sink); break;
                        }
                        throw new Exception("Expected call failure");
                    }
                    catch (ObjectDisposedException) when (scenario == "disposed") { }
                    catch (EntryPointNotFoundException) when (scenario != "disposed") { }
                    return new WeakReference(sink);
                }
            }
            """);
        NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => throw new EntryPointNotFoundException());
        var run = assembly.GetType("Demo.Probe", true)!.GetMethod("Run")!;
        var target = Assert.IsType<WeakReference>(run.Invoke(null, [scenario]));
        GC.Collect();
        Assert.False(target.IsAlive);
    }

    [Fact]
    public void AnUnsentForeignCloneUsesItsOwnVtable()
    {
        var assembly = GeneratedBindings.Compile(Source(), """
            using System;
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            using UniFFISharp.BoltFfi;
            namespace Demo;
            internal static unsafe class NativeProbe
            {
                private static int released;
                [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
                private static void Free(ulong id) => released += (int)id;
                [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
                private static ulong Clone(ulong id) => id + 1;

                public static int Run()
                {
                    var table = new SinkBridge.VTable { free = &Free, clone = &Clone };
                    var original = new BoltFFICallbackHandle { handle = 1, vtable = (nint)(&table) };
                    using var sink = (SinkProxy)SinkBridge.Wrap(original);
                    try { JobsMethods.Send(sink); }
                    catch (EntryPointNotFoundException) { }
                    if (released != 2) return -1;
                    sink.Dispose();
                    return released;
                }
            }
            """);
        NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => throw new EntryPointNotFoundException());
        var run = assembly.GetType("Demo.NativeProbe", true)!.GetMethod("Run")!;
        Assert.Equal(3, run.Invoke(null, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturningAnErrorStillTransfersTheCallback(bool fail)
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Function":{"name":"retain","symbol":"retain","callable":{"params":[{"name":"key","ty":"String"}]}}},
              {"Callback":{"name":"sink","methods":[]}}
            ]}}}
            """)!;
        var decls = library.Bindings.Native!.Decls;
        var retain = decls[0].Function!;
        retain.Parameters.Add(Callback("sink"));
        retain.ReturnType = BoltFfiType.Primitive(BoltFfiTypeKind.Int32);
        retain.HasError = true;
        retain.ErrorType = BoltFfiType.Primitive(BoltFfiTypeKind.String);
        decls[1].Callback!.RegisterSymbol = decls[1].Callback!.CreateHandleSymbol = "";
        var source = BoltFfiCodeGenerator.Generate(library, "jobs.dll", "Demo");
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(source, 2), """
            using System;
            using UniFFISharp.BoltFfi;
            using UniFFISharp.Exceptions;
            namespace Demo;

            internal static partial class NativeMethods
            {
                public static bool fail;
                public static BoltFFICallbackHandle retained;
                internal static void boltffi_free_buf(FfiBuf buffer) => FfiBuf.Free(ref buffer);
                internal static FfiBuf retain(nint key, nuint length, BoltFFICallbackHandle sink, out int output)
                {
                    retained = sink;
                    output = 42;
                    return fail ? FfiBuf.FromBytes("bad"u8.ToArray()) : default;
                }
            }

            internal static unsafe partial class SinkBridge
            {
                private sealed class Sink : ISink { }

                public static bool Check(bool fail)
                {
                    NativeMethods.fail = fail;
                    var target = new Sink();
                    try
                    {
                        if (JobsMethods.Retain("key", target) != 42 || fail) throw new Exception("Unexpected result");
                    }
                    catch (UniffiException e) when (fail && e.Message == "bad") { }
                    var h = NativeMethods.retained;
                    if (!Handles.TryGet(h.handle, out var current) || current != target) return false;
                    ((VTable*)h.vtable)->free(h.handle);
                    return !Handles.TryGet(h.handle, out _);
                }
            }
            """);
        var check = assembly.GetType("Demo.SinkBridge", true)!.GetMethod("Check")!;
        Assert.Equal(true, check.Invoke(null, [fail]));
    }
}
