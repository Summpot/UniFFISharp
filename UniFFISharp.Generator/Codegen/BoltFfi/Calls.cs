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
        bool isPartial = false) =>
        new CallBody(this, sb, func, kind, factoryType).Emit(methodName, isPartial);

    // The same return and argument plans drive the start, success, error and
    // future paths. One body belongs to a single emitted method.
    private sealed partial class CallBody(BoltFfiEmitter owner, StringBuilder sb,
        BoltFfiFunctionDecl func, CallKind kind, string? factoryType)
    {
        // The private helper passes ownership to the public constructor.
        // Named factories wrap the same native handle themselves.
        private readonly bool rawHandle = kind == CallKind.Initializer && factoryType == null;
        private readonly BoltFfiType returnType = factoryType == null ? func.ReturnType : BoltFfiType.Class(factoryType);
        private readonly string retType = factoryType ?? (kind == CallKind.Initializer ? "nint" : MapType(func.ReturnType));
        private readonly NativeResult result = new(owner, func, kind);
        private readonly MethodSignature signature = new(func);
        private bool IsAsync => func.IsAsync;
        private string Local(string name) => signature.Names.Generated(name);
        private string FutureHandle => Local("asyncFutureHandle");
        private string OutputName => Local(retType == result.ValueType ? "outVal" : "outNativeVal");

        internal void Emit(string methodName, bool isPartial)
        {
            const string indent = "        ";
            if (!rawHandle) signature.AppendDocumentation(sb, IsAsync);
            string accessibility = rawHandle ? "private" : "public";
            string staticMod = kind == CallKind.Method ? "" : "static ";
            string partialMod = isPartial ? "partial " : "";
            string declaration = signature.Declare(methodName, retType, includeDefaults: !rawHandle && !isPartial);
            if (!IsAsync) sb.AppendLine($"{indent}[MethodImpl(MethodImplOptions.AggressiveInlining)]");
            sb.AppendLine($"{indent}[global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine($"{indent}{accessibility} {staticMod}{partialMod}{declaration}");
            sb.AppendLine($"{indent}{{");
            EmitCallWithArguments(indent + "    ");
            if (IsAsync) EmitFuture(indent + "    ");
            sb.AppendLine($"{indent}}}");
            sb.AppendLine();
        }

        private void Invoke(string prefix, string call)
        {
            if (IsAsync)
            {
                sb.AppendLine($"{prefix}{FutureHandle} = {call};");
                return;
            }
            if (result.Fallible)
            {
                EmitSyncError(prefix, call);
                if (!result.HasOutValue) return;
                call = OutputName;
            }
            EmitSuccess(prefix, call);
        }

        // The success value comes from a call expression, an out argument or
        // a completed future. The managed result conversion is shared.
        private void EmitSuccess(string prefix, string value)
        {
            bool direct = !IsAsync && !result.Fallible;
            if (rawHandle)
                value = result.Handle(value);
            else if (returnType.Kind == BoltFfiTypeKind.Void)
            {
                sb.AppendLine($"{prefix}{value};");
                return;
            }
            else if (returnType.Kind == BoltFfiTypeKind.Class)
            {
                value = $"new {retType}({result.Handle(value)}, true)";
            }
            else if (returnType.Kind == BoltFfiTypeKind.Bool)
                value += " != 0";
            else if (owner.NeedsWireBuffer(returnType))
            {
                EmitReturnedBuffer(prefix, value, direct);
                return;
            }
            sb.AppendLine($"{prefix}return {value};");
        }

        private void EmitReturnedBuffer(string indent, string value, bool direct)
        {
            // Preserve FfiBuf's legacy string and byte payload acceptance on synchronous
            // calls. A future always completes with a wire-encoded value.
            string? payload = IsAsync ? null : returnType.Kind switch
            {
                BoltFfiTypeKind.String => "ReadString()",
                BoltFfiTypeKind.Bytes => "ToArray()",
                _ => null
            };
            string reader = Local(direct || IsAsync ? "reader" : "outReader");
            if (direct)
            {
                string buffer = Local("retBuf");
                sb.AppendLine($"{indent}var {buffer} = {value};");
                sb.AppendLine($"{indent}try");
                sb.AppendLine($"{indent}{{");
                if (payload != null) sb.AppendLine($"{indent}    return {buffer}.{payload};");
                else
                {
                    sb.AppendLine($"{indent}    var {reader} = new WireReader({buffer});");
                    sb.AppendLine($"{indent}    return {owner.WireReadExpr(returnType, reader)};");
                }
                sb.AppendLine($"{indent}}}");
                sb.AppendLine($"{indent}finally");
                sb.AppendLine($"{indent}{{");
                sb.AppendLine($"{indent}    if ({buffer}.ptr != 0) NativeMethods.boltffi_free_buf({buffer});");
                sb.AppendLine($"{indent}}}");
                return;
            }

            string decode = payload != null ? $"return {value}.{payload};"
                : $"var {reader} = new WireReader({value}); return {owner.WireReadExpr(returnType, reader)};";
            string guard = payload == null ? $"if ({value}.ptr != 0) " : "";
            sb.AppendLine($"{indent}try {{ {decode} }} finally {{ {guard}NativeMethods.boltffi_free_buf({value}); }}");
        }

        private void EmitManagedError(string indent, string buffer)
        {
            var error = func.ErrorType;
            if (error == null || string.IsNullOrEmpty(error.CustomTypeName))
            {
                sb.AppendLine($"{indent}throw new UniFFISharp.Exceptions.UniffiException({buffer}.ReadString());");
                return;
            }

            // Error enums derive from Exception. A record is a value type, so test
            // its boxed value before using the same fallback as a custom payload.
            string localType = error.Kind == BoltFfiTypeKind.Enum ? "var" : "object?";
            string reader = Local("errReader");
            string value = Local("errObj");
            string exception = Local("ex");
            sb.AppendLine($"{indent}var {reader} = new WireReader({buffer});");
            sb.AppendLine($"{indent}{localType} {value} = {owner.QualifyType(error)}.Decode(ref {reader});");
            sb.AppendLine($"{indent}if ({value} is global::System.Exception {exception}) throw {exception};");
            sb.AppendLine($"{indent}throw new UniFFISharp.Exceptions.UniffiException({value}?.ToString() ?? \"BoltFFI Error\");");
        }

        private void EmitSyncError(string indent, string call)
        {
            string buffer = Local("errBuf");
            sb.AppendLine($"{indent}var {buffer} = {call};");
            sb.AppendLine($"{indent}if ({buffer}.ptr != 0 && {buffer}.len > 0)");
            sb.AppendLine($"{indent}{{");
            sb.AppendLine($"{indent}    try");
            sb.AppendLine($"{indent}    {{");
            EmitManagedError(indent + "        ", buffer);
            sb.AppendLine($"{indent}    }}");
            sb.AppendLine($"{indent}    finally");
            sb.AppendLine($"{indent}    {{");
            sb.AppendLine($"{indent}        if ({buffer}.ptr != 0) NativeMethods.boltffi_free_buf({buffer});");
            sb.AppendLine($"{indent}    }}");
            sb.AppendLine($"{indent}}}");
        }

        private void EmitFuture(string indent)
        {
            var symbols = AsyncSymbols(func, kind);
            bool isVoid = retType == "void";
            string callMethod = isVoid ? "CallAsyncVoid" : $"CallAsync<{retType}>";
            sb.AppendLine($"{indent}return BoltFfiAsync.{callMethod}(");
            sb.AppendLine($"{indent}    {FutureHandle},");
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
                EmitManagedError(indent + "                ", "errBuf");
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
            if (!isVoid) EmitSuccess(indent + "        ", "retVal");
            sb.AppendLine($"{indent}    }},");
            sb.AppendLine($"{indent}    static (future) => NativeMethods.{symbols.Cancel}(future),");
            sb.AppendLine($"{indent}    static (future) => NativeMethods.{symbols.Free}(future),");
            sb.AppendLine($"{indent}    {signature.Names.Cancellation});");
        }
    }
}
