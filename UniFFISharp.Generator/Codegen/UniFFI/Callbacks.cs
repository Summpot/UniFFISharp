using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateCallbackLibrarySupport(
        CSharpCodeBuilder cb,
        CallbackInterfaceMetadata cbi,
        string crateNorm,
        Func<string, string>? namespaceResolver = null,
        IReadOnlyList<Arbitration.CallbackImplementationInfo>? callbackImplementations = null)
    {
        string cbiName = TypeHelper.ToPascalCase(cbi.Name);
        string init = new NativeSymbols(crateNorm).InitCallback(cbi.Name);
        string ifaceName = $"I{cbiName}";
        var matchedImplementations = CallbackDispatch.Implementations(callbackImplementations, ifaceName);

        var slots = new CallbackSlot[cbi.Methods.Count];
        for (int i = 0; i < slots.Length; i++) slots[i] = new CallbackSlot(cbiName, i, cbi.Methods[i]);

        // UniFFI 0.32 puts free and clone before all methods in declaration order.
        using (cb.Block($"[StructLayout(LayoutKind.Sequential)] public unsafe partial struct UniFfiVTable{cbiName}"))
        {
            cb.AppendLine("public delegate* unmanaged[Cdecl]<ulong, void> uniffiFree;");
            cb.AppendLine("public delegate* unmanaged[Cdecl]<ulong, ulong> uniffiClone;");
            foreach (var slot in slots)
                cb.AppendLine($"public {slot.Pointer} {slot.Field};");
        }
        cb.AppendLine();

        Import(cb, init, "void", "IntPtr vtable");
        foreach (var slot in slots) slot.EmitResultStruct(cb);

        // VTable pointer storage
        cb.AppendLine($"private static IntPtr _vtableAlloc_{cbiName} = IntPtr.Zero;");
        cb.AppendLine();

        // Free and Clone callbacks
        cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
        using (cb.Block($"private static void CallbackFree_{cbiName}(ulong handle)"))
        {
            cb.AppendLine($"FfiConverterType{cbiName}.handleMap.Remove(handle);");
        }
        cb.AppendLine();

        cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
        using (cb.Block($"private static ulong CallbackClone_{cbiName}(ulong handle)"))
        {
            cb.AppendLine($"return FfiConverterType{cbiName}.handleMap.TryGet(handle, out var o) && o != null ? FfiConverterType{cbiName}.handleMap.Insert(o) : 0;");
        }
        cb.AppendLine();

        var emitter = new CallbackEmitter(cb, cbiName, crateNorm, namespaceResolver, matchedImplementations);
        foreach (var slot in slots)
        {
            if (slot.Method.IsAsync) emitter.EmitAsync(slot);
            else emitter.EmitSync(slot);
        }

        // Registration method
        using (cb.Block($"public static unsafe void RegisterCallback_{cbiName}()"))
        {
            using (cb.Block($"if (_vtableAlloc_{cbiName} != IntPtr.Zero)"))
            {
                cb.AppendLine("return;");
            }
            using (cb.Block("try"))
            {
                using (cb.Block($"var vtable = new UniFfiVTable{cbiName}", ";"))
                {
                    cb.AppendLine($"uniffiFree = &CallbackFree_{cbiName},");
                    cb.AppendLine($"uniffiClone = &CallbackClone_{cbiName},");
                    foreach (var slot in slots)
                        cb.AppendLine($"{slot.Field} = &{slot.Implementation},");
                }

                cb.AppendLine($"_vtableAlloc_{cbiName} = Marshal.AllocHGlobal(sizeof(UniFfiVTable{cbiName}));");
                cb.AppendLine($"*(UniFfiVTable{cbiName}*)_vtableAlloc_{cbiName} = vtable;");
                cb.AppendLine($"{init}(_vtableAlloc_{cbiName});");
            }
            using (cb.Block("catch (EntryPointNotFoundException)"))
            {
                cb.AppendLine($"// Callback interface {cbiName} init symbol omitted; ignored.");
            }
        }
        cb.AppendLine();
    }

    private static void GenerateCallbackInterface(CSharpCodeBuilder cb, CallbackInterfaceMetadata cbi, string crateNorm, Func<string, string>? namespaceResolver = null)
    {
        string cbiName = TypeHelper.ToPascalCase(cbi.Name);
        string ifaceName = "I" + cbiName;

        // Interface definition
        var calls = new ManagedCalls(crateNorm, namespaceResolver);
        AppendDocComment(cb, cbi.Docstring);
        using (cb.Block($"public partial interface {ifaceName}"))
        {
            foreach (var m in cbi.Methods)
            {
                AppendCallDocs(cb, m.Docstring, m.Inputs);
                var signature = calls.Signature(m.Name, m.Inputs, m.ReturnType, m.IsAsync, callback: true);
                cb.AppendLine($"{signature.Declaration};");
            }
        }
        cb.AppendLine();

        // Converter
        using (cb.Block($"public sealed partial class FfiConverterType{cbiName} : FfiConverter<{ifaceName}, ulong>"))
        {
            cb.AppendLine($"public static readonly FfiConverterType{cbiName} INSTANCE = new();");
            cb.AppendLine($"public static readonly ConcurrentHandleMap<{ifaceName}> handleMap = new();");
            cb.AppendLine();
            using (cb.Block($"static FfiConverterType{cbiName}()"))
            {
                cb.AppendLine($"_UniFFILib.RegisterCallback_{cbiName}();");
            }
            cb.AppendLine();
            cb.AppendLine($"public override ulong Lower({ifaceName} value) => handleMap.Insert(value);");
            cb.AppendLine($"public override {ifaceName} Lift(ulong value) => handleMap.Get(value);");
            cb.AppendLine($"public override int AllocationSize({ifaceName} value) => 8;");
            cb.AppendLine($"public override void Write({ifaceName} value, ref BigEndianStream stream) => stream.WriteOwnedHandle(Lower(value), static h => handleMap.Remove(h));");
            cb.AppendLine($"public override {ifaceName} Read(ref BigEndianStream stream) => Lift(stream.ReadUInt64());");
        }
        cb.AppendLine();
    }
}
