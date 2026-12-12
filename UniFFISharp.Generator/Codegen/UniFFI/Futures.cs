using System;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    // All future starters hand off to the same poll, complete, free and cancel protocol.
    // The caller owns argument lowering and any receiver lifetime around the start call.
    private static void EmitFutureCall(CSharpCodeBuilder cb, UniFFIType? result, string crate,
        Func<string, string>? namespaceResolver, string errorHandler, bool valueTask = false, bool constructor = false)
    {
        var future = new NativeSymbols(crate).Future(result);
        string api = valueTask ? "UniffiRustCallValueTaskAsync" : "UniffiRustCallAsync";
        string cast = constructor ? "(IntPtr)" : "";
        cb.AppendLine($"return _UniFFIAsync.{api}(");
        cb.Indent();
        cb.AppendLine("futureHandle,");
        cb.AppendLine($"static (f, cb, d) => _UniFFILib.{future.Poll}(f, cb, d),");
        cb.AppendLine($"static (ulong f, ref UniffiRustCallStatus s) => {cast}_UniFFILib.{future.Complete}(f, ref s),");
        cb.AppendLine($"static (ulong f) => _UniFFILib.{future.Free}(f),");
        if (result != null)
        {
            string lift = constructor ? "CreateInternal(res)" : TypeHelper.IsFfiPrimitive(result)
                ? "res" : $"{TypeHelper.ConverterInstance(result, crate, namespaceResolver)}.Lift(res)";
            cb.AppendLine($"static res => {lift},");
        }
        cb.AppendLine($"{errorHandler},");
        cb.AppendLine($"static (ulong f) => _UniFFILib.{future.Cancel}(f),");
        cb.AppendLine("cancellationToken, _UniFFILib.Free");
        cb.Unindent();
        cb.AppendLine(");");
    }
}
