using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiClassTransferTests
{
    [Theory]
    [InlineData("success", false, 0)]
    [InlineData("error", false, 0)]
    [InlineData("dispose", false, 0)]
    [InlineData("missing", true, 1)]
    [InlineData("missing-dispose", false, 1)]
    [InlineData("pair", true, 1)]
    [InlineData("alias", true, 1)]
    [InlineData("mixed", true, 1)]
    [InlineData("during", false, 0)]
    [InlineData("borrow", true, 1)]
    public void OnlyACompletedInvocationTransfersAnOwnedClassArgument(string scenario, bool reusable, int releases)
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Class":{"id":7,"name":"item","release_symbol":"release_item","methods":[
                {"name":"merge","symbol":"merge","callable":{"params":[
                  {"name":"peer","payload":{"Handle":{"target":{"Class":7},"receive":"ByValue"}}}
                ]}}
              ]}},
              {"Function":{"name":"take","symbol":"take","callable":{"returns":{"ty":"I32"},"params":[
                {"name":"item","payload":{"Value":{"Handle":{"target":{"Class":7},"carrier":"U64","presence":"Required","receive":"ByValue"}}}}
              ]}}},
              {"Function":{"name":"take_error","symbol":"take_error","callable":{
                "error":{"EncodedViaReturnSlot":{"ty":"String"}},"params":[
                  {"name":"item","plan":{"Handle":{"target":{"Class":7},"receive":"ByValue"}}}
                ]}}},
              {"Function":{"name":"take_pair","symbol":"take_pair","callable":{"params":[
                {"name":"first","payload":{"Handle":{"target":{"Class":7},"receive":"ByValue"}}},
                {"name":"second","payload":{"Handle":{"target":{"Class":7},"receive":"ByValue"}}}
              ]}}},
              {"Function":{"name":"mixed","symbol":"mixed","callable":{"params":[
                {"name":"first","payload":{"Handle":{"target":{"Class":7},"receive":"ByValue"}}},
                {"name":"second","payload":{"Handle":{"target":{"Class":7},"receive":"ByRef"}}}
              ]}}},
              {"Function":{"name":"borrow","symbol":"borrow","callable":{"params":[
                {"name":"item","payload":{"Value":{"Handle":{"target":{"Class":7},"receive":"ByRef"}}}}
              ]}}}
            ]}}}
            """);
        string source = BoltFfiCodeGenerator.Generate(library!, "jobs.dll", "Demo");
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(source, 8), Native);
        var run = assembly.GetType("Demo.NativeMethods", true)!.GetMethod("Run")!;
        Assert.Equal(new[] { reusable ? 1 : 0, releases, 0 }, (int[])run.Invoke(null, [scenario])!);
    }

    private const string Native = """
        using System;
        using UniFFISharp.BoltFfi;
        using UniFFISharp.Exceptions;
        namespace Demo;

        internal static partial class NativeMethods
        {
            private static Item argument = new Item(42, true);
            private static int releases, early;
            private static string mode = "";

            internal static void release_item(nint value)
            {
                if (value != 42) throw new Exception("Wrong handle");
                releases++;
            }

            internal static int take(nint value)
            {
                if (mode == "during")
                {
                    try { JobsMethods.Borrow(argument); throw new Exception("Borrowed during transfer"); }
                    catch (InvalidOperationException e) when (e is not ObjectDisposedException) { }
                    try { argument.GetHandle(); throw new Exception("Read during transfer"); }
                    catch (InvalidOperationException e) when (e is not ObjectDisposedException) { }
                }
                if (mode.EndsWith("dispose")) argument.Dispose();
                early = releases;
                if (mode.StartsWith("missing")) throw new EntryPointNotFoundException();
                return (int)value;
            }

            internal static void borrow(nint value) { }
            internal static void mixed(nint a, nint b) => throw new Exception("Borrow during transfer");
            internal static void take_pair(nint a, nint b) => throw new Exception("Duplicate transfer entered native code");
            internal static void merge(nint self, nint peer) => throw new Exception("Aliased receiver entered native code");
            internal static FfiBuf take_error(nint value) => FfiBuf.FromBytes("denied"u8.ToArray());
            internal static void boltffi_free_buf(FfiBuf buf) => FfiBuf.Free(ref buf);

            public static int[] Run(string scenario)
            {
                mode = scenario;
                try
                {
                    switch (scenario)
                    {
                        case "alias": argument.Merge(argument); break;
                        case "mixed": JobsMethods.Mixed(argument, argument); break;
                        case "pair": JobsMethods.TakePair(argument, argument); break;
                        case "error": JobsMethods.TakeError(argument); break;
                        case "borrow": JobsMethods.Borrow(argument); break;
                        default:
                            if (JobsMethods.Take(argument) != 42) throw new Exception("Unexpected handle");
                            break;
                    }
                    if (scenario is not ("success" or "borrow" or "dispose" or "during")) throw new Exception("Expected failure");
                }
                catch (EntryPointNotFoundException) when (scenario.StartsWith("missing")) { }
                catch (InvalidOperationException) when (scenario is "alias" or "pair" or "mixed") { }
                catch (UniffiException e) when (scenario == "error" && e.Message.Contains("denied")) { }

                int reusable = 0;
                try { reusable = argument.GetHandle() == 42 ? 1 : -1; }
                catch (ObjectDisposedException) { }
                argument.Dispose();
                argument.Dispose();
                return [reusable, releases, early];
            }
        }
        """;
}
