using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class DroppedHandleTests
{
    [Theory]
    [InlineData(false, false, 1, 1, 1, 0)]
    [InlineData(true, false, 0, 0, 1, 1)]
    [InlineData(false, true, 1, 0, 2, 1)]
    [InlineData(true, true, 0, 0, 1, 1)]
    public void OnlyAnAcceptedReplyTransfersItsEmbeddedHandle(
        bool dropDuringWrite, bool failSecond, int replies, int live, int allocated, int freed)
    {
        var method = new TraitMethodMetadata
        {
            Name = "observers", IsAsync = true,
            ReturnType = new()
            {
                Kind = TypeKind.Sequence,
                InnerType = new() { Kind = TypeKind.CallbackInterface, Name = "observer" }
            }
        };
        var library = CallbackLibrary.Compile([method], """
            using System;
            using System.Buffers.Binary;
            using System.Collections.Generic;
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            using System.Threading;
            using System.Threading.Tasks;
            using UniFFISharp.Async;
            using UniFFISharp.Callbacks;
            namespace Probe;

            public sealed class Sink : IObserver
            {
                public readonly TaskCompletionSource<List<IObserver>> Pending = new();
                public Task<List<IObserver>> ObserversAsync() => Pending.Task;
            }

            internal static partial class _UniFFILib_probe
            {
                private static int replies;

                [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
                private static void Complete(ulong data, ForeignFutureStruct_Observer_0 result) => replies++;

                public static unsafe int[] Run(bool dropDuringWrite, bool failSecond)
                {
                    var sink = new Sink();
                    var vtable = (UniFfiVTableObserver*)table;
                    var id = FfiConverterTypeObserver.INSTANCE.Lower(sink);
                    var drop = new ForeignFutureDroppedCallbackStruct();
                    var complete = (delegate* unmanaged[Cdecl]<ulong, ForeignFutureStruct_Observer_0, void>)&Complete;
                    var context = new Completion();
                    var previous = SynchronizationContext.Current;
                    try
                    {
                        SynchronizationContext.SetSynchronizationContext(context);
                        vtable->m0(id, (IntPtr)complete, 1234, (IntPtr)(&drop));
                        if (!_UniFFIAsync.ForeignFuturesMap.TryGet(drop.handle, out _))
                            throw new Exception("Missing pending future");

                        var pending = drop;
                        if (dropDuringWrite)
                            beforeAllocation = () => ((delegate* unmanaged[Cdecl]<ulong, void>)pending.free)(pending.handle);
                        sink.Pending.SetResult(failSecond ? [sink, null!] : [sink]);
                        if (!context.Finished.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();

                        // The test allocator defers physical release. Read the first
                        // wire handle without changing the ownership of its buffer.
                        var bytes = new ReadOnlySpan<byte>((void*)buffers[0], 12);
                        if (BinaryPrimitives.ReadInt32BigEndian(bytes) != (failSecond ? 2 : 1)) throw new Exception("Missing item");
                        ulong item = BinaryPrimitives.ReadUInt64BigEndian(bytes[4..]);
                        if (item == 0 || item == id) throw new Exception("Invalid embedded handle");
                        bool live = FfiConverterTypeObserver.handleMap.TryGet(item, out var target);
                        if (live && target != sink) throw new Exception("Incorrect target");
                        if (live) vtable->uniffiFree(item);
                        return new[] { replies, live ? 1 : 0, buffers.Count, frees };
                    }
                    finally
                    {
                        SynchronizationContext.SetSynchronizationContext(previous);
                        context.Finished.Dispose();
                        vtable->uniffiFree(id);
                        Cleanup();
                    }
                }
            }
            """);
        int[] observed = (int[])library.GetMethod("Run")!.Invoke(null, [dropDuringWrite, failSecond])!;
        Assert.Equal(new[] { replies, live, allocated, freed }, observed);
    }
}
