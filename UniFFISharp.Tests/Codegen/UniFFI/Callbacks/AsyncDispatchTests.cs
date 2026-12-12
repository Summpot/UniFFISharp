using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class AsyncDispatchTests
{
    [Theory]
    [InlineData("completed", 0)]
    [InlineData("failed", 1)]
    [InlineData("faulted", 2)]
    [InlineData("throw-expected", 1)]
    [InlineData("throw-unexpected", 2)]
    [InlineData("missing", 2)]
    [InlineData("deferred", 0)]
    [InlineData("deferred-failure", 1)]
    [InlineData("deferred-fault", 2)]
    [InlineData("deferred-cancel", 2)]
    public void EveryOutcomeSignalsTheCallerOnce(string outcome, int expectedStatus)
    {
        var observed = Run(outcome);
        Assert.Equal(new[] { 1, expectedStatus, 1, 1 }, observed);
    }

    [Theory]
    [InlineData("deferred-drop", 0)]
    [InlineData("deferred-drop-failure", 0)]
    [InlineData("deferred-drop-fault", 0)]
    [InlineData("deferred-drop-cancel", 0)]
    [InlineData("deferred-drop-during", 1)]
    [InlineData("deferred-drop-during-failure", 1)]
    [InlineData("deferred-drop-during-fault", 1)]
    public void DropSuppressesTheReplyAndReleasesAnyUnsentBuffers(string outcome, int allocations)
    {
        Assert.Equal(new[] { 0, 0, allocations, allocations }, Run(outcome));
    }

    private static int[] Run(string outcome)
    {
        var method = new TraitMethodMetadata
        {
            Name = "fetch", IsAsync = true,
            ReturnType = new() { Kind = TypeKind.String },
            Throws = new() { Kind = TypeKind.Enum, Name = "Problem" }
        };
        var library = CallbackLibrary.Compile([method], Fixture, specialize: true);
        return (int[])library.GetMethod("Run")!.Invoke(null, [outcome])!;
    }

    private const string Fixture = """
        using System;
        using System.Runtime.CompilerServices;
        using System.Runtime.InteropServices;
        using System.Threading;
        using System.Threading.Tasks;
        using UniFFISharp.Async;
        using UniFFISharp.Callbacks;
        namespace Probe;

        public sealed class Sink(string outcome) : IObserver
        {
            public readonly TaskCompletionSource<string> Pending = new();
            public Task<string> FetchAsync() => outcome switch
            {
                "completed" => Task.FromResult("λ"),
                "failed" => Task.FromException<string>(new Problem.Failed()),
                "faulted" => Task.FromException<string>(new Exception("unexpected")),
                "throw-expected" => throw new Problem.Failed(),
                "throw-unexpected" => throw new Exception("unexpected"),
                _ => Pending.Task
            };
        }

        internal static partial class _UniFFILib_probe
        {
            private static int replies;
            private static ulong received;
            private static ForeignFutureStruct_Observer_0 reply;

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            private static void Complete(ulong data, ForeignFutureStruct_Observer_0 result)
            {
                replies++;
                received = data;
                reply = result;
            }

            private static unsafe void Drop(ForeignFutureDroppedCallbackStruct drop) =>
                ((delegate* unmanaged[Cdecl]<ulong, void>)drop.free)(drop.handle);

            public static unsafe int[] Run(string outcome)
            {
                var sink = new Sink(outcome);
                var vtable = (UniFfiVTableObserver*)table;
                var id = FfiConverterTypeObserver.INSTANCE.Lower(sink);
                var drop = new ForeignFutureDroppedCallbackStruct();
                var complete = (delegate* unmanaged[Cdecl]<ulong, ForeignFutureStruct_Observer_0, void>)&Complete;
                var context = new Completion();
                var previous = SynchronizationContext.Current;
                try
                {
                    SynchronizationContext.SetSynchronizationContext(context);
                    vtable->m0(outcome == "missing" ? 0 : id, (IntPtr)complete, 1234, (IntPtr)(&drop));
                    if (drop.free != _UniFFIAsync.DroppedCallbackPointer)
                        throw new Exception("Missing drop callback");
                    if (outcome.StartsWith("deferred"))
                    {
                        if (replies != 0 || !_UniFFIAsync.ForeignFuturesMap.TryGet(drop.handle, out _))
                            throw new Exception("Missing pending future");
                        // Deliver the native drop deterministically, either before the
                        // continuation runs or inside the allocator that builds its reply.
                        if (outcome.Contains("-during"))
                        {
                            var pending = drop;
                            beforeAllocation = () => Drop(pending);
                        }
                        else if (outcome.Contains("-drop")) Drop(drop);

                        if (outcome.EndsWith("-failure")) sink.Pending.SetException(new Problem.Failed());
                        else if (outcome.EndsWith("-fault")) sink.Pending.SetException(new Exception("unexpected"));
                        else if (outcome.EndsWith("-cancel")) sink.Pending.SetCanceled();
                        else sink.Pending.SetResult("λ");
                        if (!context.Finished.Wait(TimeSpan.FromSeconds(10)))
                            throw new TimeoutException("Callback continuation");
                    }
                    else if (drop.handle != 0) throw new Exception("Synchronous result allocated a handle");

                    if (_UniFFIAsync.ForeignFuturesMap.TryGet(drop.handle, out _))
                        throw new Exception("Leaked pending future");
                    Drop(drop);
                    if (outcome.Contains("-drop"))
                        return new[] { replies, reply.callStatus.code, buffers.Count, frees };

                    if (received != 1234) throw new Exception("Incorrect callback data");
                    if (reply.callStatus.IsSuccess())
                    {
                        if (FfiConverterString.INSTANCE.Lift(reply.returnValue) != "λ")
                            throw new Exception("Incorrect success value");
                    }
                    else if (reply.callStatus.IsError())
                    {
                        if (FfiConverterTypeProblem.INSTANCE.Lift(reply.callStatus.error_buf) is not Problem.Failed)
                            throw new Exception("Incorrect declared error");
                    }
                    else if (FfiConverterString.INSTANCE.Lift(reply.callStatus.error_buf).Length == 0)
                        throw new Exception("Missing unexpected error message");
                    return new[] { replies, reply.callStatus.code, buffers.Count, frees };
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
        """;
}
