using System.Collections.Generic;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiClassArgumentTests
{
    private static string Source(bool external = false)
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Class":{"name":"holder","release_symbol":"release_holder","initializers":[
                {"name":"new","symbol":"create","callable":{"params":[
                  {"name":"item","payload":{"Value":{"Handle":{"target":{"Class":7},"receive":"ByRef"}}}}
                ]}}
              ],"methods":[
                {"name":"inspect","symbol":"inspect","callable":{"returns":{"ty":"I32"},"params":[
                  {"name":"item","payload":{"Handle":{"target":{"Class":7},"receive":"ByMutRef"}}}
                ]}}
              ]}},
              {"Class":{"id":7,"name":"item","release_symbol":"release_item"}},
              {"Function":{"name":"read","symbol":"read","callable":{"returns":{"ty":"I32"},"params":[
                {"name":"item","ty":{"Class":7}}
              ]}}}
            ]}}}
            """);
        return BoltFfiCodeGenerator.Generate(library!, "jobs.dll", "Demo",
            suppressTypeDefinitions: external ? new HashSet<string> { "Item" } : null);
    }

    [Theory]
    [InlineData("function")]
    [InlineData("method")]
    [InlineData("constructor")]
    [InlineData("throw")]
    public void AClassArgumentRemainsAliveForTheWholeNativeInvocation(string scenario)
    {
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(Source(), 6), Native);
        var run = assembly.GetType("Demo.NativeMethods", true)!.GetMethod("Run")!;
        Assert.Equal(new[] { 0, 1, 42 }, (int[])run.Invoke(null, [scenario])!);
    }

    [Fact]
    public void SuppressedClassesStillOnlyNeedGetHandle()
    {
        GeneratedBindings.AssertCompiles(Source(external: true), """
            namespace Demo;
            public class Item { internal nint GetHandle() => 42; }
            """);
    }

    private const string Native = """
        using System;
        namespace Demo;

        internal static partial class NativeMethods
        {
            private static Item argument = new Item(42, true);
            private static int releases, during;
            private static bool fail;
            internal static void release_item(nint handle) => releases++;
            internal static void release_holder(nint handle) { }
            internal static nint create(nint item) => read(item);
            internal static int inspect(nint handle, nint item) => read(item);
            internal static int read(nint item)
            {
                argument.Dispose();
                during = releases;
                if (fail) throw new EntryPointNotFoundException();
                return (int)item;
            }

            public static int[] Run(string scenario)
            {
                using var holder = new Holder(1, true);
                int value;
                fail = scenario == "throw";
                try
                {
                    if (scenario == "constructor")
                    {
                        using var created = new Holder(argument);
                        value = (int)created.GetHandle();
                    }
                    else value = scenario == "method" ? holder.Inspect(argument) : JobsMethods.Read(argument);
                }
                catch (EntryPointNotFoundException) when (fail) { value = 42; }
                argument.Dispose();
                return [during, releases, value];
            }
        }
        """;
}
