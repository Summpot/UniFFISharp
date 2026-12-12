using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private enum CallKind { Function, Method, Initializer }

    private static (string Poll, string Complete, string Cancel, string Free) AsyncSymbols(BoltFfiFunctionDecl func, CallKind kind)
    {
        // A class member can use the historical implicit suffixes. Free functions
        // only import symbols supplied by the metadata reader.
        if (kind == CallKind.Function)
            return (func.AsyncPollSymbol, func.AsyncCompleteSymbol, func.AsyncCancelSymbol, func.AsyncFreeSymbol);
        return (func.AsyncPollSymbol ?? $"{func.Symbol}_poll", func.AsyncCompleteSymbol ?? $"{func.Symbol}_complete",
                func.AsyncCancelSymbol ?? $"{func.Symbol}_cancel", func.AsyncFreeSymbol ?? $"{func.Symbol}_free");
    }

    private static bool ShouldSuppressGCTransition(
        Dictionary<string, Arbitration.MethodEmissionConfig>? methodConfigs,
        string? className,
        BoltFfiCanonicalName name,
        bool isAsync)
    {
        if (methodConfigs == null || isAsync) return false;
        string pascal = name.ToPascalCase();
        string snake = name.ToSnakeCase();
        if (!string.IsNullOrEmpty(className))
        {
            if (methodConfigs.TryGetValue($"{className}.{pascal}", out var qcfg) && qcfg.SuppressGCTransition)
                return true;
        }
        if ((methodConfigs.TryGetValue(pascal, out var cfg) ||
             methodConfigs.TryGetValue(snake, out cfg)) && cfg.SuppressGCTransition)
        {
            return true;
        }
        return false;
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
            if (kind == CallKind.Method) parameters.Add("nint handle");
            foreach (var p in call.Parameters)
            {
                string name = ToCamel(p.Name);
                if (NeedsWireBuffer(p.Type))
                {
                    string clean = name.TrimStart('@');
                    parameters.Add($"nint {clean}_ptr, nuint {clean}_len");
                }
                else
                {
                    parameters.Add($"{MapNativeType(p.Type)} {name}");
                }
            }

            // Initializers return an owned handle. A fallible function or method
            // returns an error buffer and writes a non-void result through an out pointer.
            bool initializer = kind == CallKind.Initializer;
            bool fallible = !initializer && call.HasError;
            string valueType = initializer ? "nint" : MapNativeType(call.ReturnType);
            string result = fallible ? "FfiBuf" : valueType;
            bool hasOutValue = fallible && call.ReturnType.Kind != BoltFfiTypeKind.Void;

            if (!call.IsAsync)
            {
                if (hasOutValue) parameters.Add($"out {valueType} out_val");
                bool suppress = ShouldSuppressGCTransition(methodConfigs, owner, call.Name, call.IsAsync);
                Import(call.Symbol, result, string.Join(", ", parameters), suppress);
                return;
            }

            // Only completion carries the result. The start call returns a future.
            var symbols = AsyncSymbols(call, kind);
            Import(call.Symbol, "nint", string.Join(", ", parameters));
            Import(symbols.Poll, "sbyte", "nint future, ulong callbackData, nint callback");
            string output = hasOutValue ? $", out {valueType} outValue" : "";
            Import(symbols.Complete, result, $"nint future, out FfiStatus status{output}");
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
