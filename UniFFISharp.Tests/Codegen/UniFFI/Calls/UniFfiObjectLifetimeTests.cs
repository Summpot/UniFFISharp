using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiObjectLifetimeTests
{
    [Fact]
    public void FailedConstructionNeverPassesANullArcToRust()
    {
        var component = new ComponentInterface
        {
            CrateName = "probe", Namespace = "Probe",
            Objects = { new ObjectMetadata { Name = "receiver", Constructors = { new() { Name = "new" } } } }
        };
        var source = CodeGenerator.Generate(component, "probe.dll");
        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(source, 6), """
            using System;
            using System.Runtime.CompilerServices;
            using UniFFISharp.Types;
            namespace Probe;

            internal static partial class _UniFFILib_probe
            {
                private static int nullFrees, frees;
                private static uint ffi_probe_uniffi_contract_version() => 0;
                private static RustBuffer ffi_probe_rustbuffer_alloc(ulong n, ref UniffiRustCallStatus s) => throw new Exception();
                private static void ffi_probe_rustbuffer_free(RustBuffer b, ref UniffiRustCallStatus s) => throw new Exception();
                public static IntPtr uniffi_probe_fn_constructor_receiver_new(ref UniffiRustCallStatus s) =>
                    throw new EntryPointNotFoundException();
                public static IntPtr uniffi_probe_fn_clone_receiver(IntPtr ptr, ref UniffiRustCallStatus s) => ptr;
                public static void uniffi_probe_fn_free_receiver(IntPtr ptr, ref UniffiRustCallStatus s)
                {
                    if (ptr == IntPtr.Zero) nullFrees++;
                    else frees++;
                }

                [MethodImpl(MethodImplOptions.NoInlining)]
                private static void Exercise()
                {
                    try { _ = new Receiver(); throw new Exception("Expected constructor failure"); }
                    catch (EntryPointNotFoundException) { }
                    using var explicitRelease = Receiver.CreateInternal((IntPtr)1);
                    explicitRelease.Dispose();
                    _ = Receiver.CreateInternal((IntPtr)2);
                }

                public static int[] Check()
                {
                    Exercise();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    return new[] { nullFrees, frees };
                }
            }
            """);
        var check = assembly.GetType("Probe._UniFFILib_probe", true)!.GetMethod("Check")!;
        Assert.Equal(new[] { 0, 2 }, (int[])check.Invoke(null, null)!);
    }
}
