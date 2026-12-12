using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiClassLifetimeTests
{
    [Theory]
    [InlineData("sync")]
    [InlineData("async")]
    [InlineData("throw")]
    [InlineData("nested")]
    [InlineData("concurrent")]
    public void ClosingTheReceiverWaitsForItsLastNativeCall(string scenario)
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Class":{"name":"item","release_symbol":"release_item","methods":[
                {"name":"read","symbol":"read","callable":{"returns":{"ty":"I32"}}},
                {"name":"later","symbol":"later","callable":{"execution":"Async","returns":{"ty":"I32"}}}
              ]}}
            ]}}}
            """);
        string source = BoltFfiCodeGenerator.Generate(library!, "jobs.dll", "Demo");
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(source, 8), Native);
        var run = assembly.GetType("Demo.NativeMethods", true)!.GetMethod("Run")!;
        Assert.Equal(new[] { 0, 1, 42, 2 }, (int[])run.Invoke(null, [scenario])!);
    }

    private const string Native = """
        using System;
        using System.Threading;
        using System.Threading.Tasks;
        using UniFFISharp.BoltFfi;
        namespace Demo;

        internal static partial class NativeMethods
        {
            private static Item receiver = new Item(41, true);
            private static int during, releases, rejected;
            private static string mode = "";

            internal static void release_item(nint handle)
            {
                if (handle != 41) throw new Exception("Wrong handle");
                Interlocked.Increment(ref releases);
            }

            internal static int read(nint handle)
            {
                if (mode == "nested")
                {
                    mode = "sync";
                    int result = receiver.Read();
                    during = releases;
                    return result;
                }
                if (mode == "concurrent") Parallel.For(0, 32, _ => receiver.Dispose());
                else receiver.Dispose();
                during = Volatile.Read(ref releases);
                try { receiver.GetHandle(); } catch (ObjectDisposedException) { rejected++; }
                if (mode == "throw") throw new EntryPointNotFoundException();
                return (int)handle + 1;
            }

            internal static nint later(nint handle) => read(handle);
            internal static unsafe sbyte boltffi_async_later_poll(nint future, ulong data, nint callback)
            {
                ((delegate* unmanaged[Cdecl]<ulong, sbyte, void>)callback)(data, 0);
                return 0;
            }
            internal static int boltffi_async_later_complete(nint future, out FfiStatus status)
            {
                status = default;
                return (int)future;
            }
            internal static void boltffi_async_later_cancel(nint future) { }
            internal static void boltffi_async_later_free(nint future) { }

            public static int[] Run(string scenario)
            {
                mode = scenario;
                int value;
                try { value = mode == "async" ? receiver.LaterAsync().GetAwaiter().GetResult() : receiver.Read(); }
                catch (EntryPointNotFoundException) when (mode == "throw") { value = 42; }
                receiver.Dispose();
                try { receiver.Read(); } catch (ObjectDisposedException) { rejected++; }
                return [during, releases, value, rejected];
            }
        }
        """;
}
