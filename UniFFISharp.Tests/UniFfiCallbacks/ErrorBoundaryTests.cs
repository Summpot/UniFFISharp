using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class ErrorBoundaryTests
{
    [Theory]
    [InlineData("declared", false, 1)]
    [InlineData("unexpected", false, 2)]
    [InlineData("missing", false, 2)]
    [InlineData("declared", true, 2)]
    [InlineData("unexpected", true, 2)]
    [InlineData("missing", true, 2)]
    [InlineData("message", false, 2)]
    public void AFailedErrorEncoderLeavesAnEmptyUnexpectedStatus(string reason, bool allocatorFails, int code)
    {
        var method = new TraitMethodMetadata
        {
            Name = "run", Throws = new() { Kind = TypeKind.Enum, Name = "Problem" }
        };
        bool fault = allocatorFails || reason == "message";
        var library = CallbackLibrary.Compile([method], """
            using System;
            using UniFFISharp.Types;
            namespace Probe;

            public sealed class Sink(string reason) : IObserver
            {
                private sealed class BadMessage : Exception
                {
                    public override string Message => throw new InvalidOperationException();
                }

                public void Run()
                {
                    if (reason == "declared") throw new Problem.Failed("failure");
                    if (reason == "message") throw new BadMessage();
                    throw new InvalidOperationException("unexpected");
                }
            }

            internal static partial class _UniFFILib_probe
            {
                public static unsafe int[] Check(string reason, bool fail)
                {
                    var id = FfiConverterTypeObserver.INSTANCE.Lower(new Sink(reason));
                    var vtable = (UniFfiVTableObserver*)table;
                    try
                    {
                        if (fail) beforeAllocation = () => throw new InvalidOperationException();
                        var status = new UniffiRustCallStatus();
                        status.error_buf.data = new IntPtr(1); // Must be overwritten even if encoding fails.
                        vtable->m0(reason == "missing" ? 0 : id, IntPtr.Zero, &status);
                        return new[] { (int)status.code, status.error_buf.data == IntPtr.Zero ? 0 : 1 };
                    }
                    finally
                    {
                        vtable->uniffiFree(id);
                        Cleanup();
                    }
                }
            }
            """, managedEntries: fault);

        var result = (int[])library.GetMethod("Check")!.Invoke(null, [reason, allocatorFails])!;
        Assert.Equal(new[] { code, fault ? 0 : 1 }, result);
    }

    [Theory]
    [InlineData(true, "Callback returned a null Task.")]
    [InlineData(false, "No available handles")]
    public void AsyncStartupFailureRepliesOnceWithoutPublishingAHandle(bool nullTask, string message)
    {
        var method = new TraitMethodMetadata { Name = "run", IsAsync = true };
        var library = CallbackLibrary.Compile([method], """
            using System;
            using System.Threading.Tasks;
            using UniFFISharp.Async;
            using UniFFISharp.Callbacks;
            namespace Probe;

            public sealed class Sink(bool nullTask) : IObserver
            {
                public Task RunAsync() => nullTask ? null! : new TaskCompletionSource().Task;
            }

            // Limit only this assembly's foreign map, leaving concurrent tests unaffected.
            internal static class _UniFFIAsync
            {
                public static IntPtr DroppedCallbackPointer => global::UniFFISharp.Async._UniFFIAsync.DroppedCallbackPointer;
                public static class ForeignFuturesMap
                {
                    public static ulong Insert(UniffiForeignFutureHandle item) =>
                        throw new InvalidOperationException("No available handles");

                    public static bool Remove(ulong id, out UniffiForeignFutureHandle? item)
                    {
                        item = null;
                        return false;
                    }
                }
            }

            internal static partial class _UniFFILib_probe
            {
                private static int replies;
                private static ulong received;
                private static ForeignFutureStruct_Observer_0 reply;

                private static void Complete(ulong data, ForeignFutureStruct_Observer_0 result)
                {
                    replies++;
                    received = data;
                    reply = result;
                }

                public static unsafe string Check(bool nullTask)
                {
                    var id = FfiConverterTypeObserver.INSTANCE.Lower(new Sink(nullTask));
                    var vtable = (UniFfiVTableObserver*)table;
                    try
                    {
                        var drop = new ForeignFutureDroppedCallbackStruct { handle = 1 };
                        var complete = (delegate* managed<ulong, ForeignFutureStruct_Observer_0, void>)&Complete;
                        vtable->m0(id, (IntPtr)complete, 42, (IntPtr)(&drop));
                        if (replies != 1 || received != 42 || reply.callStatus.code != 2 ||
                            drop.handle != 0 || drop.free != _UniFFIAsync.DroppedCallbackPointer)
                            throw new Exception("Invalid startup error reply");
                        return FfiConverterString.INSTANCE.Lift(reply.callStatus.error_buf);
                    }
                    finally
                    {
                        vtable->uniffiFree(id);
                        Cleanup();
                    }
                }
            }
            """, managedEntries: true);
        Assert.Equal(message, library.GetMethod("Check")!.Invoke(null, [nullTask]));
    }
}
