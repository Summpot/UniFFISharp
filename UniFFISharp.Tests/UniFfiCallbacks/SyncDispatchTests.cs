using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class SyncDispatchTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AHookCanHandleTheCallOrLeaveItToTheImplementation(bool specialize)
    {
        TraitMethodMetadata[] methods =
        [
            new()
            {
                Name = "measure",
                Inputs =
                [
                    new() { Name = "class", Type = new() { Kind = TypeKind.String } },
                    new() { Name = "fast", Type = new() { Kind = TypeKind.Boolean } }
                ],
                ReturnType = new() { Kind = TypeKind.Int32 },
                Throws = new() { Kind = TypeKind.Enum, Name = "Problem" }
            },
            new() { Name = "finish" }
        ];
        var library = CallbackLibrary.Compile(methods, """
            using System;
            using UniFFISharp.Types;
            namespace Probe;

            public sealed class Sink : IObserver
            {
                public int Calls;
                public int Measure(string @class, bool fast)
                {
                    Calls++;
                    if (fast) throw new Exception("Expected hook");
                    return @class.Length;
                }
                public void Finish() => Calls++;
            }

            internal static partial class _UniFFILib_probe
            {
                static partial void TryDevirtualize_Observer_0(IObserver target, string @class,
                    bool fast, ref int result, ref bool handled)
                {
                    if (!fast) return;
                    handled = true;
                    result = 42;
                }

                public static unsafe int[] Run()
                {
                    try
                    {
                        var vtable = (UniFfiVTableObserver*)table;
                        var sink = new Sink();
                        var id = FfiConverterTypeObserver.INSTANCE.Lower(sink);
                        var clone = vtable->uniffiClone(id);
                        vtable->uniffiFree(id);
                        if (id == clone || vtable->uniffiClone(id) != 0) throw new Exception("Invalid clone");
                        var status = new UniffiRustCallStatus();
                        var text = FfiConverterString.INSTANCE;
                        int direct = 0, fallback = 0;
                        vtable->m0(clone, text.Lower("first"), 1, (IntPtr)(&direct), &status);
                        if (!status.IsSuccess()) throw new Exception("Hook");
                        vtable->m0(clone, text.Lower("λab"), 0, (IntPtr)(&fallback), &status);
                        if (!status.IsSuccess()) throw new Exception("Fallback");
                        vtable->m1(clone, IntPtr.Zero, &status);
                        vtable->uniffiFree(clone);
                        if (!status.IsSuccess() || FfiConverterTypeObserver.handleMap.TryGet(clone, out _))
                            throw new Exception("Void dispatch or release");
                        return new[] { direct, fallback, sink.Calls, buffers.Count, frees };
                    }
                    finally { Cleanup(); }
                }
            }
            """, specialize);

        var observations = (int[])library.GetMethod("Run")!.Invoke(null, null)!;
        Assert.Equal(new[] { 42, 3, 2, 2, 2 }, observations);
    }
}
