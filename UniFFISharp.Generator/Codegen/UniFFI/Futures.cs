using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private readonly partial struct ManagedCall
    {
        // Only the start call needs the receiver. Polling and completion use
        // the future handle independently of the receiver's lifetime.
        internal void EmitFutureCall(CSharpCodeBuilder cb, string entryPoint, UniFFIType? result,
            string errorHandler, string? receiver = null, bool valueTask = false, bool constructor = false)
        {
            if (receiver != null) cb.AppendLine("IncrementCallCounter();");
            cb.AppendLine($"ulong {FutureHandle};");
            if (receiver == null) Invoke(cb, entryPoint, FutureHandle);
            else
            {
                using (cb.Block("try")) Invoke(cb, entryPoint, FutureHandle, receiver);
                using (cb.Block("finally")) cb.AppendLine("DecrementCallCounter();");
            }

            var future = new NativeSymbols(crate).Future(result);
            string api = valueTask ? "UniffiRustCallValueTaskAsync" : "UniffiRustCallAsync";
            cb.AppendLine($"return _UniFFIAsync.{api}(");
            cb.Indent();
            cb.AppendLine($"{FutureHandle},");
            cb.AppendLine($"static (f, cb, d) => _UniFFILib.{future.Poll}(f, cb, d),");
            cb.AppendLine($"static (ulong f, ref UniffiRustCallStatus s) => {future.CompletionCast}_UniFFILib.{future.Complete}(f, ref s),");
            cb.AppendLine($"static (ulong f) => _UniFFILib.{future.Free}(f),");
            if (result != null)
            {
                string lift = constructor ? "CreateInternal(res)" : LiftResult(result, "res");
                cb.AppendLine($"static res => {lift},");
            }
            cb.AppendLine($"{errorHandler},");
            cb.AppendLine($"static (ulong f) => _UniFFILib.{future.Cancel}(f),");
            cb.AppendLine($"{names.Cancellation}, _UniFFILib.Free");
            cb.Unindent();
            cb.AppendLine(");");
        }
    }
}
