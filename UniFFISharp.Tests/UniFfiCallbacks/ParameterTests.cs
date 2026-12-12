using System.Linq;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class CallbackParameterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CdeclInputsDoNotShadowTheHookReceiverOrFuture(bool specialize)
    {
        static TraitMethodMetadata Method(bool async, params string[] args) => new()
        {
            Name = async ? "later" : "read",
            IsAsync = async,
            Inputs = args.Select(name => new FnParamMetadata { Name = name, Type = UniFFIType.Primitive(TypeKind.Int32) }).ToList(),
            ReturnType = UniFFIType.Primitive(TypeKind.Int32)
        };
        var library = CallbackLibrary.Compile([
            Method(false, "target", "result", "handled", "obj", "direct0", "uniffi_handle", "call_status", "res"),
            Method(true, "callback_task", "future_handle", "foreign_handle", "uniffi_future_callback", "uniffi_callback_data", "uniffi_out_return")
        ], """
            using System;
            using System.Runtime.CompilerServices;
            using System.Runtime.InteropServices;
            using System.Threading.Tasks;
            using UniFFISharp.Callbacks;
            using UniFFISharp.Types;
            namespace Probe;

            public sealed class Sink : IObserver
            {
                public int Read(int a, int b, int c, int d, int e, int f, int g, int h) =>
                    (a,b,c,d,e,f,g,h) == (1,2,3,4,5,6,7,8) ? 42 : -1;
                public Task<int> LaterAsync(int a, int b, int c, int d, int e, int f) =>
                    Task.FromResult((a,b,c,d,e,f) == (1,2,3,4,5,6) ? 43 : -2);
            }

            internal static partial class _UniFFILib_probe
            {
                private static int response;

                [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
                private static void Complete(ulong data, ForeignFutureStruct_Observer_1 reply) =>
                    response = data == 101 && reply.callStatus.IsSuccess() ? reply.returnValue : -3;

                public static unsafe int[] Run()
                {
                    try
                    {
                        var vtable = (UniFfiVTableObserver*)table;
                        var id = FfiConverterTypeObserver.INSTANCE.Lower(new Sink());
                        var status = new UniffiRustCallStatus();
                        int result = 0;
                        vtable->m0(id, 1, 2, 3, 4, 5, 6, 7, 8, (IntPtr)(&result), &status);
                        var drop = new ForeignFutureDroppedCallbackStruct();
                        var complete = (delegate* unmanaged[Cdecl]<ulong, ForeignFutureStruct_Observer_1, void>)&Complete;
                        vtable->m1(id, 1, 2, 3, 4, 5, 6, (IntPtr)complete, 101, (IntPtr)(&drop));
                        vtable->uniffiFree(id);
                        return [status.IsSuccess() ? result : -4, response];
                    }
                    finally { Cleanup(); }
                }
            }
            """, specialize);
        Assert.Equal(new[] { 42, 43 }, (int[])library.GetMethod("Run")!.Invoke(null, null)!);
        var observer = library.Assembly.GetType("Probe.IObserver")!;
        Assert.Equal(new[] { "target", "result", "handled", "obj", "direct0", "uniffiHandle", "callStatus", "res" },
            observer.GetMethod("Read")!.GetParameters().Select(p => p.Name));
    }
}
