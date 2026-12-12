using System;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private void EmitMethod(
        StringBuilder sb,
        BoltFfiFunctionDecl func,
        CallKind kind,
        string methodName,
        string? factoryType = null,
        bool isPartial = false)
    {
        const string indent = "        ";
        bool isAsync = func.IsAsync;
        // The private helper passes ownership to the public constructor.
        // Named factories wrap the same native handle themselves.
        bool rawHandle = kind == CallKind.Initializer && factoryType == null;
        var returnType = factoryType == null ? func.ReturnType : BoltFfiType.Class(factoryType);
        string retType = rawHandle ? "nint" : factoryType ?? MapType(returnType);
        var result = new NativeResult(this, func, kind);
        if (!rawHandle) AppendMethodDocumentation(sb, func, isAsync);
        string accessibility = rawHandle ? "private" : "public";
        string staticMod = kind == CallKind.Method ? "" : "static ";
        string partialMod = isPartial ? "partial " : "";
        string signature = ManagedSignature(func, methodName, retType, includeDefaults: !rawHandle);
        if (!isAsync) sb.AppendLine($"{indent}[MethodImpl(MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine($"{indent}[global::System.Runtime.CompilerServices.SkipLocalsInit]");
        sb.AppendLine($"{indent}{accessibility} {staticMod}{partialMod}{signature}");
        sb.AppendLine($"{indent}{{");
        EmitCallWithArguments(sb, func, kind, result, retType, indent + "    ", Invoke);
        if (isAsync) EmitFuture(sb, func, kind, result, retType, indent + "    ", EmitSuccess);
        sb.AppendLine($"{indent}}}");
        sb.AppendLine();

        void Invoke(string prefix, string call)
        {
            if (isAsync)
            {
                sb.AppendLine($"{prefix}asyncFutureHandle = {call};");
                return;
            }
            if (result.Fallible)
            {
                EmitSyncError(sb, func.ErrorType, prefix, call);
                if (!result.HasOutValue) return;
                call = result.OutputName(retType);
            }
            EmitSuccess(prefix, call);
        }

        // The success value comes from a call expression, an out argument or
        // a completed future. Only direct calls need a temporary for ownership.
        void EmitSuccess(string prefix, string value)
        {
            bool direct = !isAsync && !result.Fallible;
            if (rawHandle)
                value = result.Handle(value);
            else if (returnType.Kind == BoltFfiTypeKind.Void)
            {
                sb.AppendLine($"{prefix}{value};");
                return;
            }
            else if (returnType.Kind == BoltFfiTypeKind.Class)
            {
                if (direct)
                {
                    sb.AppendLine($"{prefix}nint handle = {value};");
                    value = "handle";
                }
                value = $"new {retType}({result.Handle(value)}, true)";
            }
            else if (returnType.Kind == BoltFfiTypeKind.Bool)
                value += " != 0";
            else if (NeedsWireBuffer(returnType))
            {
                EmitReturnedBuffer(sb, returnType, prefix, value, direct, isAsync);
                return;
            }
            sb.AppendLine($"{prefix}return {value};");
        }
    }

    private void EmitReturnedBuffer(StringBuilder sb, BoltFfiType type, string indent, string value,
        bool direct, bool isAsync)
    {
        // Preserve FfiBuf's legacy string and byte payload acceptance on synchronous
        // calls. A future always completes with a wire-encoded value.
        string? payload = isAsync ? null : type.Kind switch
        {
            BoltFfiTypeKind.String => "ReadString()",
            BoltFfiTypeKind.Bytes => "ToArray()",
            _ => null
        };
        if (direct)
        {
            sb.AppendLine($"{indent}var retBuf = {value};");
            sb.AppendLine($"{indent}try");
            sb.AppendLine($"{indent}{{");
            if (payload != null) sb.AppendLine($"{indent}    return retBuf.{payload};");
            else
            {
                sb.AppendLine($"{indent}    var reader = new WireReader(retBuf);");
                sb.AppendLine($"{indent}    return {WireReadExpr(type)};");
            }
            sb.AppendLine($"{indent}}}");
            sb.AppendLine($"{indent}finally");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    if (retBuf.ptr != 0) NativeMethods.boltffi_free_buf(retBuf);");
            sb.AppendLine($"{indent}}}");
            return;
        }

        string reader = isAsync ? "reader" : "outReader";
        string decode = payload != null ? $"return {value}.{payload};"
            : $"var {reader} = new WireReader({value}); return {WireReadExpr(type, reader)};";
        string guard = payload == null ? $"if ({value}.ptr != 0) " : "";
        sb.AppendLine($"{indent}try {{ {decode} }} finally {{ {guard}NativeMethods.boltffi_free_buf({value}); }}");
    }

    private void EmitManagedError(StringBuilder sb, BoltFfiType? error, string indent, bool isAsync)
    {
        if (error == null || string.IsNullOrEmpty(error.CustomTypeName))
        {
            if (!isAsync) sb.AppendLine($"{indent}string errMsg = errBuf.ReadString();");
            string message = isAsync ? "errBuf.ReadString()" : "errMsg";
            sb.AppendLine($"{indent}throw new UniFFISharp.Exceptions.UniffiException({message});");
            return;
        }

        // Error enums derive from Exception. A record is a value type, so test
        // its boxed value before using the same fallback as a custom payload.
        string localType = error.Kind == BoltFfiTypeKind.Enum ? "var" : "object?";
        sb.AppendLine($"{indent}var errReader = new WireReader(errBuf);");
        sb.AppendLine($"{indent}{localType} errObj = {QualifyType(error)}.Decode(ref errReader);");
        sb.AppendLine($"{indent}if (errObj is global::System.Exception ex) throw ex;");
        sb.AppendLine($"{indent}throw new UniFFISharp.Exceptions.UniffiException(errObj?.ToString() ?? \"BoltFFI Error\");");
    }

    private void EmitSyncError(StringBuilder sb, BoltFfiType? error, string indent, string call)
    {
        sb.AppendLine($"{indent}var errBuf = {call};");
        sb.AppendLine($"{indent}if (errBuf.ptr != 0 && errBuf.len > 0)");
        sb.AppendLine($"{indent}{{");
        sb.AppendLine($"{indent}    try");
        sb.AppendLine($"{indent}    {{");
        EmitManagedError(sb, error, indent + "        ", isAsync: false);
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine($"{indent}    finally");
        sb.AppendLine($"{indent}    {{");
        sb.AppendLine($"{indent}        if (errBuf.ptr != 0) NativeMethods.boltffi_free_buf(errBuf);");
        sb.AppendLine($"{indent}    }}");
        sb.AppendLine($"{indent}}}");
    }

    private void EmitFuture(StringBuilder sb, BoltFfiFunctionDecl func, CallKind kind,
        NativeResult result, string retType, string indent, Action<string, string> emitSuccess)
    {
        var symbols = AsyncSymbols(func, kind);
        bool isVoid = retType == "void";
        string callMethod = isVoid ? "CallAsyncVoid" : $"CallAsync<{retType}>";
        sb.AppendLine($"{indent}return BoltFfiAsync.{callMethod}(");
        sb.AppendLine($"{indent}    asyncFutureHandle,");
        sb.AppendLine($"{indent}    static (future, cbData, cb) => NativeMethods.{symbols.Poll}(future, cbData, cb),");
        sb.AppendLine($"{indent}    static (future, cancellationToken) =>");
        sb.AppendLine($"{indent}    {{");
        if (result.Fallible)
        {
            string outValue = result.HasOutValue ? $", out {result.ValueType} retVal" : "";
            sb.AppendLine($"{indent}        var errBuf = NativeMethods.{symbols.Complete}(future, out FfiStatus status{outValue});");
            sb.AppendLine($"{indent}        try");
            sb.AppendLine($"{indent}        {{");
            sb.AppendLine($"{indent}            BoltFfiAsync.ThrowIfStatus(status, cancellationToken);");
            sb.AppendLine($"{indent}            if (errBuf.ptr != 0 && errBuf.len > 0)");
            sb.AppendLine($"{indent}            {{");
            EmitManagedError(sb, func.ErrorType, indent + "                ", isAsync: true);
            sb.AppendLine($"{indent}            }}");
            sb.AppendLine($"{indent}        }}");
            sb.AppendLine($"{indent}        finally {{ if (errBuf.ptr != 0) NativeMethods.boltffi_free_buf(errBuf); }}");
        }
        else
        {
            string assign = isVoid ? "" : "var retVal = ";
            sb.AppendLine($"{indent}        {assign}NativeMethods.{symbols.Complete}(future, out FfiStatus status);");
            sb.AppendLine($"{indent}        BoltFfiAsync.ThrowIfStatus(status, cancellationToken);");
        }
        if (!isVoid) emitSuccess(indent + "        ", "retVal");
        sb.AppendLine($"{indent}    }},");
        sb.AppendLine($"{indent}    static (future) => NativeMethods.{symbols.Cancel}(future),");
        sb.AppendLine($"{indent}    static (future) => NativeMethods.{symbols.Free}(future),");
        sb.AppendLine($"{indent}    cancellationToken);");
    }
}
