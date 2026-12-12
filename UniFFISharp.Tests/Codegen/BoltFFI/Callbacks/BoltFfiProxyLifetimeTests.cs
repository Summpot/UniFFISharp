using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiProxyLifetimeTests
{
    [Theory]
    [InlineData("Call")]
    [InlineData("Nested")]
    [InlineData("Clone")]
    [InlineData("Concurrent")]
    public void DisposeRejectsNewCallsButKeepsTheOwnerUntilTheLastVTableCallReturns(string scenario)
    {
        var callback = BoltFfiCallbackDecl.FromJson(JsonNode.Parse("""
            {"name":"observer","methods":[{"name":"read","callable":{"returns":{"ty":"I32"}}}]}
            """));
        callback.RegisterSymbol = callback.CreateHandleSymbol = "";
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Callback, Callback = callback } } };
        var metadata = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        string source = BoltFfiCodeGenerator.Generate(metadata, "demo.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source, Consumer);
        var run = assembly.GetType("Demo.ObserverBridge", true)!.GetMethod("Run")!;
        Assert.Equal(new[] { 0, 1, 42, 2 }, (int[])run.Invoke(null, [scenario])!);
    }

    private const string Consumer = """
        using System;
        using System.Runtime.CompilerServices;
        using System.Runtime.InteropServices;
        using System.Threading;
        using System.Threading.Tasks;
        using UniFFISharp.BoltFfi;
        namespace Demo;

        internal static unsafe partial class ObserverBridge
        {
            private static ObserverProxy proxy = null!;
            private static int frees, during;
            private static bool nested;
            private static readonly ManualResetEventSlim entered = new(), resume = new();

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static void Release(ulong handle) => Interlocked.Add(ref frees, handle == 41 ? 1 : 100);

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static int Read(ulong id)
            {
                if (nested)
                {
                    nested = false;
                    int value = proxy.Read();
                    during = frees;
                    return value;
                }
                proxy.Dispose();
                during = frees;
                return (int)id + 1;
            }

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static ulong Copy(ulong id)
            {
                proxy.Dispose();
                during = frees;
                return id + 1;
            }

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static int Wait(ulong id)
            {
                entered.Set();
                return resume.Wait(TimeSpan.FromSeconds(20)) ? (int)id + 1 : -1;
            }

            public static int[] Run(string scenario)
            {
                nested = scenario == "Nested";
                var table = new VTable { free = &Release, clone = &Copy, read = &Read };
                if (scenario == "Concurrent") table.read = &Wait;
                proxy = (ObserverProxy)Wrap(new BoltFFICallbackHandle { handle = 41, vtable = (nint)(&table) });
                int value;
                if (scenario == "Concurrent")
                {
                    var task = Task.Run(proxy.Read);
                    try
                    {
                        if (!entered.Wait(TimeSpan.FromSeconds(20))) throw new TimeoutException();
                        Parallel.For(0, 32, _ => proxy.Dispose());
                        during = Volatile.Read(ref frees);
                    }
                    finally { resume.Set(); }
                    value = task.GetAwaiter().GetResult();
                }
                else if (scenario == "Clone")
                {
                    var copy = Create(proxy);
                    value = copy.vtable == (nint)(&table) ? (int)copy.handle : -1;
                }
                else value = proxy.Read();

                proxy.Dispose();
                int rejected = 0;
                try { proxy.Read(); } catch (ObjectDisposedException) { rejected++; }
                try { Create(proxy); } catch (ObjectDisposedException) { rejected++; }
                return [during, frees, value, rejected];
            }
        }
        """;
}
