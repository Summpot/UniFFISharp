using System;
using System.IO;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedObjectMethodPreparationReleasesOnlyOwnedArguments(bool asynchronous)
    {
        var ci = new ComponentInterface { CrateName = "probe", Namespace = "Probe" };
        var receiver = new ObjectMetadata { Name = "receiver" };
        ci.Objects.Add(receiver);
        receiver.Methods.Add(new MethodMetadata
        {
            Name = "send", IsAsync = asynchronous,
            Inputs = { new() { Name = "first", Type = UniFFIType.Primitive(TypeKind.String) },
                       new() { Name = "second", Type = UniFFIType.Primitive(TypeKind.Bytes) } }
        });

        string source = CodeGenerator.Generate(ci, "probe.dll");
        // Keep the generated object and converters, substituting a counting allocator
        // for the Rust exports. The second allocation fails before Rust receives either argument.
        int library = source.IndexOf("internal static partial class _UniFFILib_probe", StringComparison.Ordinal);
        string method = asynchronous ? "SendAsync" : "Send";
        string nativeReturn = asynchronous ? "ulong" : "void";
        string statusParam = asynchronous ? "" : ", ref UniffiRustCallStatus status";
        string futures = asynchronous ? """
            public static void ffi_probe_rust_future_poll_void(ulong f, IntPtr cb, ulong d) => throw new Exception();
            public static void ffi_probe_rust_future_complete_void(ulong f, ref UniffiRustCallStatus s) => throw new Exception();
            public static void ffi_probe_rust_future_free_void(ulong f) { }
            public static void ffi_probe_rust_future_cancel_void(ulong f) { }
            """ : "";
        source = source.Substring(0, library) + $$"""
            internal static partial class _UniFFILib_probe
            {
                public static int allocations, frees;
                public static RustBuffer Alloc(int size)
                {
                    if (++allocations == 2) throw new InvalidOperationException();
                    return new RustBuffer { data = Marshal.AllocHGlobal(size), capacity = (ulong)size };
                }
                public static void Free(RustBuffer buffer) { Marshal.FreeHGlobal(buffer.data); frees++; }
                public static void uniffi_probe_fn_free_receiver(IntPtr ptr, ref UniffiRustCallStatus s) { }
                public static IntPtr uniffi_probe_fn_clone_receiver(IntPtr ptr, ref UniffiRustCallStatus s) => ptr;
                public static {{nativeReturn}} uniffi_probe_fn_method_receiver_send(IntPtr ptr, RustBuffer a, RustBuffer b{{statusParam}}) => throw new Exception();
                {{futures}}
            }
            public static class Fixture
            {
                public static int[] Run()
                {
                    using var receiver = Receiver.CreateInternal((IntPtr)1);
                    try { receiver.{{method}}("test", new byte[8]); } catch (InvalidOperationException) { }
                    receiver.Dispose();
                    try { receiver.{{method}}("test", new byte[8]); } catch (ObjectDisposedException) { }
                    return new[] { _UniFFILib_probe.allocations, _UniFFILib_probe.frees };
                }
            }
            """;
        using var image = new MemoryStream();
        var emit = GeneratedBindings.Preview(source).Emit(image);
        Assert.True(emit.Success, string.Join(Environment.NewLine, emit.Diagnostics));
        var fixture = System.Reflection.Assembly.Load(image.ToArray()).GetType("Probe.Fixture")!;
        Assert.Equal(new[] { 2, 1 }, (int[])fixture.GetMethod("Run")!.Invoke(null, null)!);
    }
}
