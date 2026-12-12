using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    // Imports and generated call sites must always refer to the same symbol.
    private readonly struct NativeSymbols(string crate)
    {
        private static string Lower(string name) => TypeHelper.SanitizeIdentifier(name.ToLowerInvariant());

        internal string Alloc => $"ffi_{crate}_rustbuffer_alloc";
        internal string Release => $"ffi_{crate}_rustbuffer_free";
        internal string ContractVersion => $"ffi_{crate}_uniffi_contract_version";
        internal string Checksum(string name) => $"uniffi_{crate}_checksum_func_{Lower(name)}";
        internal string Function(string name) => $"uniffi_{crate}_fn_func_{Lower(name)}";
        internal string Clone(string owner) => $"uniffi_{crate}_fn_clone_{Lower(owner)}";
        internal string Free(string owner) => $"uniffi_{crate}_fn_free_{Lower(owner)}";
        internal string Constructor(string owner, string name) => $"uniffi_{crate}_fn_constructor_{Lower(owner)}_{Lower(name)}";
        internal string Method(string owner, string name) => $"uniffi_{crate}_fn_method_{Lower(owner)}_{Lower(name)}";
        internal string InitCallback(string name) => $"uniffi_{crate}_fn_init_callback_vtable_{Lower(name)}";

        internal FutureSymbols Future(UniFFIType? result)
        {
            // UniFFI lowers bool to i8. Normalize before selecting both the
            // future export family and its completion signature.
            var carrier = result?.Kind == TypeKind.Boolean ? UniFFIType.Primitive(TypeKind.Int8) : result;
            return new(crate, TypeHelper.FutureSuffix(carrier), TypeHelper.FutureCompleteFfiType(carrier));
        }
    }

    private readonly struct FutureSymbols(string crate, string suffix, string resultType)
    {
        internal string Suffix => suffix;
        internal string ResultType => resultType;
        internal bool IsPointer => resultType == "IntPtr";
        internal string CompletionCast => IsPointer ? "(IntPtr)" : "";
        internal string Poll => $"ffi_{crate}_rust_future_poll_{suffix}";
        internal string Cancel => $"ffi_{crate}_rust_future_cancel_{suffix}";
        internal string Complete => $"ffi_{crate}_rust_future_complete_{suffix}";
        internal string Free => $"ffi_{crate}_rust_future_free_{suffix}";
    }

    private static void Import(CSharpCodeBuilder cb, string symbol, string result, string parameters, bool suppress = false)
    {
        cb.AppendLine($"[DllImport(DllName, EntryPoint = \"{symbol}\", CallingConvention = CallingConvention.Cdecl)]");
        if (suppress) cb.AppendLine("[SuppressGCTransition]");
        cb.AppendLine($"public static extern {result} {symbol}({parameters});");
        cb.AppendLine();
    }

    private static void GenerateNativeImports(CSharpCodeBuilder cb, ComponentInterface ci,
        NativeSymbols symbols, CodeGeneratorOptions options)
    {
        const string status = "ref UniffiRustCallStatus status";
        Import(cb, symbols.Alloc, "RustBuffer", $"ulong size, {status}", suppress: true);
        Import(cb, symbols.Release, "void", $"RustBuffer buffer, {status}", suppress: true);
        Import(cb, symbols.ContractVersion, "uint", "", suppress: true);

        // Keep the first declaration order. A single u64 export can serve
        // both object pointers and full-width numbers or callback handles.
        var futures = new List<FutureSymbols>();
        void RequestFuture(UniFFIType? result)
        {
            var future = symbols.Future(result);
            for (int i = 0; i < futures.Count; i++)
            {
                if (futures[i].Suffix != future.Suffix) continue;
                if (futures[i].IsPointer) futures[i] = future;
                return;
            }
            futures.Add(future);
        }

        foreach (var fn in ci.Functions)
            if (fn.IsAsync) RequestFuture(fn.ReturnType);
        foreach (var obj in ci.Objects)
        {
            if (IsTypeSuppressed(options, obj.Name, TypeHelper.ToPascalCase(obj.Name))) continue;
            foreach (var ctor in obj.Constructors)
                if (ctor.IsAsync) RequestFuture(UniFFIType.Primitive(TypeKind.Interface));
            foreach (var method in obj.Methods)
                if (method.IsAsync) RequestFuture(method.ReturnType);
        }

        foreach (var future in futures)
        {
            Import(cb, future.Poll, "void", "ulong handle, IntPtr callback, ulong data");
            Import(cb, future.Cancel, "void", "ulong handle");
            Import(cb, future.Complete, future.ResultType, $"ulong handle, {status}");
            Import(cb, future.Free, "void", "ulong handle");
        }

        void DeclareCall(string symbol, string name, IReadOnlyList<FnParamMetadata> inputs, UniFFIType? result,
            bool isAsync, string? owner = null, bool constructor = false)
        {
            var parameters = new List<string>();
            var names = ParameterNames.For(inputs, static p => p.Name);
            if (owner != null && !constructor) parameters.Add($"IntPtr {names.Generated("ptr")}");
            for (int i = 0; i < inputs.Count; i++)
                parameters.Add($"{TypeHelper.ToFfiType(inputs[i].Type)} {names[i]}");

            // A future is started without a call status. Its completion supplies the status.
            if (!isAsync) parameters.Add($"ref UniffiRustCallStatus {names.Generated("status")}");
            string ffi = isAsync ? "ulong" : constructor ? "IntPtr" : result == null ? "void" : TypeHelper.ToFfiType(result);
            string managed = constructor && name == "new" ? owner! : TypeHelper.ToPascalCase(name);
            bool suppress = Arbitration.MethodEmissionConfig.ShouldSuppressGCTransition(
                options.MethodConfigs, owner, managed, name, isAsync);
            Import(cb, symbol, ffi, string.Join(", ", parameters), suppress);
        }

        foreach (var fn in ci.Functions)
        {
            if (!options.SkipChecksums && fn.Checksum.HasValue)
                Import(cb, symbols.Checksum(fn.Name), "ushort", "", suppress: true);
            DeclareCall(symbols.Function(fn.Name), fn.Name, fn.Inputs, fn.ReturnType, fn.IsAsync);
        }
        foreach (var obj in ci.Objects)
        {
            string owner = TypeHelper.ToPascalCase(obj.Name);
            if (IsTypeSuppressed(options, obj.Name, owner)) continue;
            Import(cb, symbols.Clone(obj.Name), "IntPtr", $"IntPtr ptr, {status}", suppress: true);
            Import(cb, symbols.Free(obj.Name), "void", $"IntPtr ptr, {status}");
            foreach (var ctor in obj.Constructors)
                DeclareCall(symbols.Constructor(obj.Name, ctor.Name), ctor.Name, ctor.Inputs, null,
                    ctor.IsAsync, owner, constructor: true);
            foreach (var method in obj.Methods)
                DeclareCall(symbols.Method(obj.Name, method.Name), method.Name, method.Inputs, method.ReturnType,
                    method.IsAsync, owner);
        }
    }
}
