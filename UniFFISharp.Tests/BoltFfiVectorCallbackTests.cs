using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiVectorCallbackTests
{
    [Theory]
    [InlineData("Receive", 42)]
    [InlineData("Send", 42)]
    [InlineData("Empty", 17)]
    [InlineData("TooLong", 0)]
    public void DirectArgumentsUseElementCountsForNumbersAndBytesForRecords(string operation, int expected)
    {
        var callback = BoltFfiCallbackDecl.FromJson(JsonNode.Parse("""
            {"name":"observer","methods":[{"name":"score","callable":{"returns":{"ty":"I32"},"params":[
              {"name":"numbers","payload":{"DirectVec":{"element":"I32"}}},
              {"name":"points","payload":{"DirectVec":{"element":{"Record":"point"}}}},
              {"name":"note","ty":"String"}
            ]}}]}
            """));
        callback.RegisterSymbol = callback.CreateHandleSymbol = "";
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Callback, Callback = callback } } };
        var metadata = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        string source = BoltFfiCodeGenerator.Generate(metadata, "demo.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source, Consumer);
        var bridge = assembly.GetType("Demo.ObserverBridge", true)!;
        Assert.Equal(expected, bridge.GetMethod(operation)!.Invoke(null, null));
    }

    // The two ends use independent reference implementations. A proxy to
    // its own vtable could mask errors that cancel out on the way back.
    private const string Consumer = """
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        using System.Runtime.InteropServices;
        using UniFFISharp.BoltFfi;
        namespace Demo;

        public readonly record struct Point(int X, int Y)
        {
            public void Encode(ref ValueWireWriter writer) { writer.WriteI32(X); writer.WriteI32(Y); }
        }

        public sealed class Sink : IObserver
        {
            public int Score(List<int> numbers, List<Point> points, string note) =>
                note != "A" ? -1 : numbers.Count == 0 && points.Count == 0 ? 17 :
                numbers is [7, 9, 11] && points is [(-5, 4), (-4, 20)] ? 42 : -2;
        }

        internal static unsafe partial class ObserverBridge
        {
            public static int Receive() => Invoke(3);
            public static int TooLong() => Invoke(0x40000000);

            private static int Invoke(nuint count)
            {
                var handle = Create(new Sink());
                var table = (VTable*)handle.vtable;
                int* numbers = stackalloc int[] { 7, 9, 11 };
                Point* points = stackalloc Point[] { new(-5, 4), new(-4, 20) };
                byte* note = stackalloc byte[] { 1, 0, 0, 0, 65 };
                try
                {
                    // A null pointer makes the overflow check safe even on a broken reader.
                    return table->score(handle.handle, count == 3 ? (nint)numbers : 0, count,
                        count == 3 ? (nint)points : 0, count == 3 ? (nuint)16 : 0, (nint)note, 5);
                }
                finally { table->free(handle.handle); }
            }

            public static int Send() => Call([7, 9, 11], [new(-5, 4), new(-4, 20)]);
            public static int Empty() => Call([], []);

            private static int Call(List<int> numbers, List<Point> points)
            {
                var table = new VTable { score = &Inspect, free = &Release };
                using var proxy = (ObserverProxy)Wrap(new BoltFFICallbackHandle { handle = 9, vtable = (nint)(&table) });
                return proxy.Score(numbers, points, "A");
            }

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static void Release(ulong handle) { }

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static int Inspect(ulong handle, nint numbers, nuint count, nint points, nuint bytes, nint note, nuint length)
            {
                if (handle != 9 || length != 5 || ((byte*)note)[4] != 65) return -1;
                if (count == 0 && bytes == 0) return 17;
                if (count != 3 || bytes != 16) return -2;
                int* a = (int*)numbers;
                Point* b = (Point*)points;
                return a[0] + a[1] + a[2] + b[0].X + b[0].Y + b[1].X + b[1].Y;
            }
        }
        """;
}
