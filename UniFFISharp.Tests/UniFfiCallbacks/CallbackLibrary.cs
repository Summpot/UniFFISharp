using System;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

// Replace just the four P/Invokes. Keep the generated Cdecl table, converters,
// dispatch and foreign-future protocol intact. Each fixture owns its assembly.
internal static class CallbackLibrary
{
    internal static Type Compile(TraitMethodMetadata[] methods, string fixture, bool specialize = false,
        bool managedEntries = false)
    {
        var ci = new ComponentInterface { CrateName = "probe", Namespace = "Probe" };
        ci.CallbackInterfaces.Add(new CallbackInterfaceMetadata { Name = "observer", Methods = [.. methods] });
        if (methods.Any(m => m.Throws != null))
            ci.Enums.Add(new EnumMetadata
            {
                Name = "Problem", Shape = EnumShape.ErrorFlat, Variants = [new() { Name = "Failed" }]
            });
        var candidate = new CallbackImplementationInfo("global::Probe.Sink", "Sink", true, ["IObserver"]);
        string source = CodeGenerator.Generate(ci, "probe.dll", null, null, specialize ? [candidate] : null);
        Assert.Equal(specialize, source.Contains("obj is global::Probe.Sink direct0"));

        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var imports = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(SyntaxKind.ExternKeyword)).ToArray();
        Assert.Equal(4, imports.Length);
        var generated = root.RemoveNodes(imports, SyntaxRemoveOptions.KeepNoTrivia)!.ToFullString();
        if (managedEntries)
        {
            // Fault injection checks the generated body using a managed table.
            // Escaping exceptions would terminate the process on a native stack.
            generated = generated.Replace("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]", "")
                .Replace("delegate* unmanaged[Cdecl]", "delegate* managed");
        }
        return GeneratedBindings.Compile(generated, Exports, fixture).GetType("Probe._UniFFILib_probe", true)!;
    }

    private const string Exports = """
        using System;
        using System.Collections.Generic;
        using System.Runtime.InteropServices;
        using System.Threading;
        using UniFFISharp.Types;
        namespace Probe;
        // Observe the generated async-void continuation's finally block,
        // including cases that intentionally send no result.
        internal sealed class Completion : SynchronizationContext
        {
            public readonly ManualResetEventSlim Finished = new();
            public override void OperationCompleted() => Finished.Set();
        }

        internal static partial class _UniFFILib_probe
        {
            private static readonly List<IntPtr> buffers = new();
            private static Action beforeAllocation = static () => { };
            private static int frees;
            private static IntPtr table;
            private static uint ffi_probe_uniffi_contract_version() => 0;
            private static void uniffi_probe_fn_init_callback_vtable_observer(IntPtr vtable) => table = vtable;

            private static RustBuffer ffi_probe_rustbuffer_alloc(ulong size, ref UniffiRustCallStatus status)
            {
                beforeAllocation();
                var data = Marshal.AllocHGlobal(checked((int)size));
                buffers.Add(data);
                return new RustBuffer { data = data, capacity = size };
            }

            // Count release attempts. Actual memory remains valid until the test
            // ends so a second lift is detected without freeing a pointer twice.
            private static void ffi_probe_rustbuffer_free(RustBuffer buffer, ref UniffiRustCallStatus status) => frees++;

            private static void Cleanup()
            {
                foreach (var p in buffers) Marshal.FreeHGlobal(p);
                Marshal.FreeHGlobal(table);
            }
        }
        """;
}
