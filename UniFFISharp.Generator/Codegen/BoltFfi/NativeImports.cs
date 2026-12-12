using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private enum CallKind { Function, Method, Initializer }

    // Both DllImport and the callback table expand a buffered parameter to a
    // pointer/length pair. Names and types must stay in the same order.
    private readonly struct NativeParameter
    {
        internal readonly BoltFfiType Type;
        internal readonly string Name;
        internal readonly string Local;
        private readonly string? directType;

        internal NativeParameter(BoltFfiEmitter emitter, BoltFfiType type, string name)
        {
            Type = type;
            Name = name;
            Local = Name.TrimStart('@');
            directType = emitter.NeedsWireBuffer(Type) ? null : emitter.MapNativeType(Type);
        }

        internal bool IsSlice => directType == null;
        internal string? CallbackBridge => Type.Kind == BoltFfiTypeKind.Callback && !string.IsNullOrEmpty(Type.CustomTypeName)
            ? $"{ToPascal(Type.CustomTypeName)}Bridge" : null;
        internal bool RequiresScope => IsSlice || CallbackBridge != null;

        internal string Argument => Type.Kind switch
        {
            BoltFfiTypeKind.Class => $"{Name}.GetHandle()",
            BoltFfiTypeKind.Bool => $"({Name} ? (byte)1 : (byte)0)",
            _ => Name
        };

        internal string Types => directType ?? "nint, nuint";
        internal string Declaration(string? value = null) => IsSlice
            ? $"nint {Local}_ptr, nuint {Local}_len"
            : $"{directType} {value ?? Name}";
    }

    // A fallible export returns an encoded error and writes its success value
    // through an out pointer. The native class handle carrier is a u64, even
    // when the managed wrapper stores the underlying pointer as nint.
    private readonly struct NativeResult
    {
        internal readonly string ValueType;
        internal readonly bool Fallible;
        internal bool HasOutValue => Fallible && ValueType != "void";
        internal string ReturnType => Fallible ? "FfiBuf" : ValueType;
        internal string InitialReturnType { get; }

        internal NativeResult(BoltFfiEmitter emitter, BoltFfiFunctionDecl call, CallKind kind)
        {
            Fallible = call.HasError;
            ValueType = kind == CallKind.Initializer || call.ReturnType.Kind == BoltFfiTypeKind.Class
                ? Fallible ? "ulong" : "nint"
                : emitter.MapNativeType(call.ReturnType);
            InitialReturnType = call.IsAsync ? "nint" : ReturnType;
        }

        internal string OutputName(string managedType) => managedType == ValueType ? "outVal" : "outNativeVal";
        internal string Handle(string value) => Fallible ? $"unchecked((nint)checked((nuint){value}))" : value;
    }

    private static (string Poll, string Complete, string Cancel, string Free) AsyncSymbols(BoltFfiFunctionDecl func, CallKind kind)
    {
        // A class member can use the historical implicit suffixes. Free functions
        // only import symbols supplied by the metadata reader.
        if (kind == CallKind.Function)
            return (func.AsyncPollSymbol, func.AsyncCompleteSymbol, func.AsyncCancelSymbol, func.AsyncFreeSymbol);
        return (func.AsyncPollSymbol ?? $"{func.Symbol}_poll", func.AsyncCompleteSymbol ?? $"{func.Symbol}_complete",
                func.AsyncCancelSymbol ?? $"{func.Symbol}_cancel", func.AsyncFreeSymbol ?? $"{func.Symbol}_free");
    }

    private void EmitNativeMethods(
        StringBuilder sb,
        string libraryFileName,
        Dictionary<string, Arbitration.MethodEmissionConfig>? methodConfigs = null)
    {
        string libStem = Path.GetFileNameWithoutExtension(libraryFileName);
        if (libStem.StartsWith("lib", StringComparison.OrdinalIgnoreCase))
        {
            libStem = libStem.Substring(3);
        }

        sb.AppendLine("    internal static partial class NativeMethods");
        sb.AppendLine("    {");
        sb.AppendLine($"        private const string NativeLib = \"{TypeHelper.EscapeStringLiteral(libStem)}\";");
        sb.AppendLine();
        var emitted = new HashSet<string>(StringComparer.Ordinal);

        void Import(string symbol, string result, string parameters, bool suppress = false)
        {
            if (string.IsNullOrEmpty(symbol) || !emitted.Add(symbol)) return;
            if (suppress) sb.AppendLine("        [SuppressGCTransition]");
            sb.AppendLine($"        [DllImport(NativeLib, EntryPoint = \"{TypeHelper.EscapeStringLiteral(symbol)}\", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]");
            sb.AppendLine($"        internal static extern {result} {symbol}({parameters});");
            sb.AppendLine();
        }

        void ImportCall(BoltFfiFunctionDecl call, CallKind kind, string? owner = null)
        {
            if (string.IsNullOrEmpty(call.Symbol) || emitted.Contains(call.Symbol)) return;
            var parameters = new List<string>();
            var signature = new MethodSignature(call);
            if (kind == CallKind.Method) parameters.Add("nint handle");
            foreach (var p in signature.NativeParameters(this))
                parameters.Add(p.Declaration());

            var result = new NativeResult(this, call, kind);
            if (!call.IsAsync)
            {
                if (result.HasOutValue) parameters.Add($"out {result.ValueType} out_val");
                bool suppress = Arbitration.MethodEmissionConfig.ShouldSuppressGCTransition(
                    methodConfigs, owner, call.Name.ToPascalCase(), call.Name.ToSnakeCase(), call.IsAsync);
                Import(call.Symbol, result.InitialReturnType, string.Join(", ", parameters), suppress);
                return;
            }

            // Only completion carries the result. The start call returns a future.
            var symbols = AsyncSymbols(call, kind);
            Import(call.Symbol, result.InitialReturnType, string.Join(", ", parameters));
            Import(symbols.Poll, "sbyte", "nint future, ulong callbackData, nint callback");
            string output = result.HasOutValue ? $", out {result.ValueType} outValue" : "";
            Import(symbols.Complete, result.ReturnType, $"nint future, out FfiStatus status{output}");
            Import(symbols.Cancel, "void", "nint future");
            Import(symbols.Free, "void", "nint future");
        }

        Import("boltffi_free_buf", "void", "FfiBuf buf", suppress: true);
        foreach (var decl in decls)
        {
            switch (decl.Kind)
            {
                case BoltFfiDeclKind.Function when decl.Function is { } function:
                    ImportCall(function, CallKind.Function);
                    break;
                case BoltFfiDeclKind.Class when decl.Class is { } cls:
                    string owner = cls.Name.ToPascalCase();
                    foreach (var init in cls.Initializers) ImportCall(init, CallKind.Initializer, owner);
                    foreach (var method in cls.Methods) ImportCall(method, CallKind.Method, owner);
                    Import(cls.ReleaseSymbol, "void", "nint handle");
                    break;
                case BoltFfiDeclKind.Callback when decl.Callback is { } callback:
                    Import(callback.RegisterSymbol, "void", "nint vtable");
                    Import(callback.CreateHandleSymbol, "BoltFFICallbackHandle", "ulong handle");
                    break;
                case BoltFfiDeclKind.Stream when decl.Stream is { } stream:
                    Import(stream.SubscribeSymbol, "ulong", "");
                    Import(stream.PopBatchSymbol, "FfiBuf", "ulong subscription, nuint maxCount");
                    Import(stream.WaitSymbol, "int", "ulong subscription, int timeoutMs");
                    Import(stream.PollSymbol, "int", "ulong subscription");
                    Import(stream.UnsubscribeSymbol, "void", "ulong subscription");
                    Import(stream.FreeSymbol, "void", "ulong subscription");
                    break;
            }
        }

        sb.AppendLine("    }");
        sb.AppendLine();
    }
}
