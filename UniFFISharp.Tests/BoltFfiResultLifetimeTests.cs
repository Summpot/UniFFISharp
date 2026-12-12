using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiResultLifetimeTests
{
    [Theory]
    [InlineData("empty")]
    [InlineData("declared")]
    [InlineData("corrupt")]
    [InlineData("future-empty")]
    [InlineData("future-declared")]
    [InlineData("future-status")]
    [InlineData("value-ok")]
    [InlineData("value-status")]
    [InlineData("value-corrupt")]
    [InlineData("value-cancelled")]
    public void TheCallerReleasesEachReturnedBufferExactlyOnce(string scenario)
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Function":{"name":"fetch","symbol":"fetch","callable":{
                "error":{"EncodedViaReturnSlot":{"ty":"String"}},"returns":{"ty":"I32"}
              }}},
              {"Function":{"name":"lookup","symbol":"lookup","callable":{"execution":"Async",
                "error":{"EncodedViaReturnSlot":{"ty":"String"}},"returns":{"ty":"I32"}
              }}},
              {"Function":{"name":"label","symbol":"label","callable":{"execution":"Async","returns":{"ty":"String"}}}}
            ]}}}
            """);
        var source = BoltFfiCodeGenerator.Generate(library!, "jobs.dll", "Demo");
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(source, 12), Native);
        var run = assembly.GetType("Demo.NativeMethods", true)!.GetMethod("Run")!;
        Assert.Equal(1, run.Invoke(null, [scenario]));
    }

    private const string Native = """
        using System;
        using System.IO;
        using UniFFISharp.BoltFfi;
        using UniFFISharp.Exceptions;
        namespace Demo;

        internal static unsafe partial class NativeMethods
        {
            private static int releases;
            private static FfiBuf buffer;
            private static FfiStatus completion;

            internal static void boltffi_free_buf(FfiBuf value)
            {
                if (value.ptr == 0 || value.ptr != buffer.ptr) throw new Exception("Unowned buffer");
                releases++;
                FfiBuf.Free(ref buffer);
            }

            internal static FfiBuf fetch(out int answer) { answer = 42; return buffer; }

            internal static nint lookup() => 1;
            internal static sbyte boltffi_async_lookup_poll(nint f, ulong data, nint cb)
            {
                ((delegate* unmanaged[Cdecl]<ulong, sbyte, void>)cb)(data, 0);
                return 0;
            }
            internal static FfiBuf boltffi_async_lookup_complete(nint f, out FfiStatus status, out int answer)
            {
                status = completion;
                return fetch(out answer);
            }
            internal static void boltffi_async_lookup_cancel(nint f) { }
            internal static void boltffi_async_lookup_free(nint f) { }

            internal static nint label() => 2;
            internal static sbyte boltffi_async_label_poll(nint f, ulong data, nint cb) => boltffi_async_lookup_poll(f, data, cb);
            internal static FfiBuf boltffi_async_label_complete(nint f, out FfiStatus status)
            {
                status = completion;
                return buffer;
            }
            internal static void boltffi_async_label_cancel(nint f) { }
            internal static void boltffi_async_label_free(nint f) { }

            public static int Run(string scenario)
            {
                buffer = FfiBuf.FromBytes("payload"u8.ToArray());
                if (scenario.EndsWith("empty")) buffer.len = 0;
                if (scenario.EndsWith("corrupt")) buffer.len = buffer.cap + 1;
                if (scenario.EndsWith("status")) completion.code = 2;
                if (scenario.EndsWith("cancelled")) completion.code = 4;
                try
                {
                    if (scenario.StartsWith("value"))
                    {
                        if (JobsMethods.LabelAsync().GetAwaiter().GetResult() != "payload") throw new Exception("Wrong value");
                    }
                    else
                    {
                        int value = scenario.StartsWith("future")
                            ? JobsMethods.LookupAsync().GetAwaiter().GetResult() : JobsMethods.Fetch();
                        if (value != 42) throw new Exception("Wrong value");
                    }
                    if (scenario is not ("empty" or "future-empty" or "value-ok")) throw new Exception("Expected failure");
                }
                catch (BoltFfiException e) when (scenario.EndsWith("status") && e.Code == 2) { }
                catch (OperationCanceledException) when (scenario.EndsWith("cancelled")) { }
                catch (UniffiException e) when (scenario.EndsWith("declared") && e.Message == "payload") { }
                catch (EndOfStreamException) when (scenario.EndsWith("corrupt")) { }
                finally { FfiBuf.Free(ref buffer); }
                return releases;
            }
        }
        """;
}
