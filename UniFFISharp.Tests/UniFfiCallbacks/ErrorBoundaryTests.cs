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
}
