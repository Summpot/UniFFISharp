using System.Collections.Generic;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiArgumentLifetimeTests
{
    [Theory]
    [InlineData("call", "allocation")]
    [InlineData("future", "allocation")]
    [InlineData("new", "allocation")]
    [InlineData("open", "allocation")]
    [InlineData("schedule", "allocation")]
    [InlineData("read", "missing")]
    [InlineData("read-future", "missing")]
    [InlineData("call", "missing")]
    [InlineData("future", "missing")]
    [InlineData("new", "missing")]
    [InlineData("open", "missing")]
    [InlineData("schedule", "missing")]
    [InlineData("call", "cleanup")]
    [InlineData("call", "success")]
    [InlineData("call", "panic")]
    public void OnlyAnAcceptedCallTransfersArguments(string path, string outcome)
    {
        var receiver = new UniFFIType { Kind = TypeKind.Interface, Name = "receiver" };
        List<FnParamMetadata> inputs =
        [
            new() { Name = "sink", Type = new() { Kind = TypeKind.CallbackInterface, Name = "observer" } },
            new() { Name = "peer", Type = receiver },
            new() { Name = "label", Type = UniFFIType.Primitive(TypeKind.String) },
            new() { Name = "peers", Type = new() { Kind = TypeKind.Sequence, InnerType = receiver } },
            new() { Name = "payload", Type = UniFFIType.Primitive(TypeKind.Bytes) }
        ];
        var model = new ComponentInterface
        {
            CrateName = "probe", Namespace = "Probe",
            CallbackInterfaces = { new() { Name = "observer" } },
            Functions =
            {
                new() { Name = "send", Inputs = inputs, ReturnType = UniFFIType.Primitive(TypeKind.Int32) },
                new() { Name = "queue", Inputs = inputs, ReturnType = receiver, IsAsync = true }
            },
            Objects =
            {
                new()
                {
                    Name = "receiver",
                    Methods =
                    {
                        new() { Name = "read" },
                        new() { Name = "read_later", ReturnType = receiver, IsAsync = true }
                    },
                    Constructors =
                    {
                        new() { Name = "new", Inputs = inputs },
                        new() { Name = "open", Inputs = inputs },
                        new() { Name = "schedule", Inputs = inputs, IsAsync = true }
                    }
                }
            }
        };
        string source = GeneratedBindings.WithoutImports(CodeGenerator.Generate(model, "probe.dll"), 17);
        var library = GeneratedBindings.Compile(source, Exports).GetType("Probe._UniFFILib_probe", true)!;
        var observed = (int[])library.GetMethod("Run")!.Invoke(null, [path, outcome])!;
        bool scalarMethod = path is "read" or "read-future";
        int count = scalarMethod ? 0 : outcome == "allocation" ? 2 : 3;
        int arcs = scalarMethod ? 1 : 2;
        Assert.Equal(new[] { count, count, arcs, arcs, 0 }, observed);
    }

    [Fact]
    public void HandwrittenCustomLowerDoesNotNeedToImplementNewMembers()
    {
        var component = new ComponentInterface
        {
            CrateName = "test", Namespace = "Demo",
            Functions =
            {
                new()
                {
                    Name = "send",
                    Inputs = { new() { Name = "user", Type = new() { Kind = TypeKind.Custom, Name = "account" } } }
                }
            }
        };
        var source = CodeGenerator.Generate(component, "test.dll");
        GeneratedBindings.AssertCompiles(source, """
            using UniFFISharp.Types;
            namespace Demo;
            public sealed class Account { }
            internal sealed class FfiConverterTypeAccount
            {
                public static readonly FfiConverterTypeAccount INSTANCE = new();
                public RustBuffer Lower(Account value) => default;
            }
            """);

        var assembly = GeneratedBindings.Compile(GeneratedBindings.WithoutImports(source, 4), """
            using System;
            using UniFFISharp.Converters;
            using UniFFISharp.Streams;
            using UniFFISharp.Types;
            namespace Demo;
            public sealed class Account { }
            internal sealed class FfiConverterTypeAccount : FfiConverterRustBuffer<Account>
            {
                public static readonly FfiConverterTypeAccount INSTANCE = new();
                public int Releases;
                public override RustBuffer Lower(Account value) => new RustBuffer { data = (IntPtr)1 };
                public override void Free(RustBuffer value) => Releases++;
                public override RustBuffer Alloc(int size) => throw new Exception();
                public override int AllocationSize(Account value) => throw new Exception();
                public override Account Read(ref BigEndianStream stream) => throw new Exception();
                public override void Write(Account value, ref BigEndianStream stream) => throw new Exception();
            }
            internal static partial class _UniFFILib_test
            {
                private static uint ffi_test_uniffi_contract_version() => 0;
                private static RustBuffer ffi_test_rustbuffer_alloc(ulong n, ref UniffiRustCallStatus s) => throw new Exception();
                private static void ffi_test_rustbuffer_free(RustBuffer b, ref UniffiRustCallStatus s) => throw new Exception();
                public static void uniffi_test_fn_func_send(RustBuffer b, ref UniffiRustCallStatus s) => throw new EntryPointNotFoundException();
                public static int Check()
                {
                    try { TestMethods.Send(new Account()); }
                    catch (EntryPointNotFoundException) { }
                    return FfiConverterTypeAccount.INSTANCE.Releases;
                }
            }
            """);
        var check = assembly.GetType("Demo._UniFFILib_test", true)!.GetMethod("Check")!;
        Assert.Equal(1, check.Invoke(null, null));
    }

    private const string Exports = """
        using System;
        using System.Collections.Generic;
        using System.Runtime.CompilerServices;
        using System.Runtime.InteropServices;
        using UniFFISharp.Exceptions;
        using UniFFISharp.Types;
        namespace Probe;

        internal static partial class _UniFFILib_probe
        {
            private sealed class Sink : IObserver { }
            private static string mode = "";
            private static IntPtr table;
            private static List<IntPtr> buffers = new();
            private static HashSet<IntPtr> freed = new(), released = new();
            private static int clones;
            private static uint ffi_probe_uniffi_contract_version() => 0;
            private static void uniffi_probe_fn_init_callback_vtable_observer(IntPtr p) => table = p;

            private static RustBuffer ffi_probe_rustbuffer_alloc(ulong n, ref UniffiRustCallStatus s)
            {
                if (mode == "allocation" && buffers.Count == 2) throw new InvalidOperationException("alloc");
                var ptr = Marshal.AllocHGlobal((int)n);
                buffers.Add(ptr);
                return new RustBuffer { data = ptr, capacity = n };
            }

            private static void ffi_probe_rustbuffer_free(RustBuffer buffer, ref UniffiRustCallStatus s)
            {
                if (!buffers.Contains(buffer.data)) throw new Exception("Unknown pointer");
                if (!freed.Add(buffer.data)) throw new Exception("Duplicate buffer free");
                if (freed.Count == 1 && mode == "cleanup") throw new InvalidOperationException("free");
            }

            public static IntPtr uniffi_probe_fn_clone_receiver(IntPtr p, ref UniffiRustCallStatus s) => (IntPtr)(10 + ++clones);
            public static void uniffi_probe_fn_free_receiver(IntPtr p, ref UniffiRustCallStatus s)
            {
                if (p != (IntPtr)1 && !released.Add(p)) throw new Exception("Duplicate Arc free");
            }

            public static int uniffi_probe_fn_func_send(ulong id, IntPtr peer, RustBuffer a, RustBuffer b, RustBuffer c, ref UniffiRustCallStatus status)
            {
                if (mode != "success" && mode != "panic") throw new EntryPointNotFoundException();
                // Model the native side accepting every resource before returning its status.
                if (!FfiConverterTypeObserver.handleMap.Remove(id)) throw new Exception("Missing callback");
                var stream = b.AsStream();
                if (stream.ReadInt32() != 1) throw new Exception("Incorrect object count");
                uniffi_probe_fn_free_receiver((IntPtr)stream.ReadInt64(), ref status);
                uniffi_probe_fn_free_receiver(peer, ref status);
                Free(a);
                Free(b);
                Free(c);
                if (mode == "panic") status.code = 2;
                return 42;
            }

            public static void uniffi_probe_fn_method_receiver_read(IntPtr p, ref UniffiRustCallStatus s) => throw new EntryPointNotFoundException();
            public static ulong uniffi_probe_fn_method_receiver_read_later(IntPtr p) => throw new EntryPointNotFoundException();
            public static ulong uniffi_probe_fn_func_queue(ulong id, IntPtr p, RustBuffer a, RustBuffer b, RustBuffer c) => throw new EntryPointNotFoundException();
            public static IntPtr uniffi_probe_fn_constructor_receiver_new(ulong id, IntPtr p, RustBuffer a, RustBuffer b, RustBuffer c, ref UniffiRustCallStatus s) => throw new EntryPointNotFoundException();
            public static IntPtr uniffi_probe_fn_constructor_receiver_open(ulong id, IntPtr p, RustBuffer a, RustBuffer b, RustBuffer c, ref UniffiRustCallStatus s) => throw new EntryPointNotFoundException();
            public static ulong uniffi_probe_fn_constructor_receiver_schedule(ulong id, IntPtr p, RustBuffer a, RustBuffer b, RustBuffer c) => throw new EntryPointNotFoundException();
            public static void ffi_probe_rust_future_poll_u64(ulong f, IntPtr cb, ulong d) => throw new Exception();
            public static IntPtr ffi_probe_rust_future_complete_u64(ulong f, ref UniffiRustCallStatus s) => throw new Exception();
            public static void ffi_probe_rust_future_free_u64(ulong f) => throw new Exception();
            public static void ffi_probe_rust_future_cancel_u64(ulong f) => throw new Exception();

            [MethodImpl(MethodImplOptions.NoInlining)]
            private static WeakReference Exercise(string path)
            {
                using var peer = Receiver.CreateInternal((IntPtr)1);
                var sink = new Sink();
                try
                {
                    switch (path)
                    {
                        case "read": peer.Read(); break;
                        case "read-future": _ = peer.ReadLaterAsync(); break;
                        case "call":
                            int result = ProbeMethods.Send(sink, peer, "λ", [peer], [42]);
                            if (mode == "success" && result == 42) return new WeakReference(sink);
                            break;
                        case "future": _ = ProbeMethods.QueueAsync(sink, peer, "λ", [peer], [42]); break;
                        case "new": _ = new Receiver(sink, peer, "λ", [peer], [42]); break;
                        case "open": _ = Receiver.Open(sink, peer, "λ", [peer], [42]); break;
                        case "schedule": _ = Receiver.ScheduleAsync(sink, peer, "λ", [peer], [42]); break;
                    }
                    throw new Exception("Call returned unexpectedly");
                }
                catch (InvalidOperationException ex) when (mode == "allocation" && ex.Message == "alloc") { }
                catch (InvalidOperationException ex) when (mode == "cleanup" && ex.Message == "free") { }
                catch (EntryPointNotFoundException) when (mode == "missing") { }
                catch (PanicException) when (mode == "panic") { }
                return new WeakReference(sink);
            }

            public static int[] Run(string path, string outcome)
            {
                mode = outcome;
                try
                {
                    var target = Exercise(path);
                    GC.Collect();
                    return new[] { buffers.Count, freed.Count, clones, released.Count, target.IsAlive ? 1 : 0 };
                }
                finally
                {
                    foreach (var p in buffers) Marshal.FreeHGlobal(p);
                    Marshal.FreeHGlobal(table);
                }
            }
        }
        """;
}
