using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    // The function pointer and its implementation must agree on every ABI
    // parameter, including the callback handle and the sync/async trailer.
    private readonly struct CallbackSlot
    {
        internal TraitMethodMetadata Method { get; }
        internal string Id { get; }
        internal string Field { get; }
        internal string Pointer { get; }
        internal string Implementation => $"CallbackMethod_{Id}";
        internal string ResultStruct => $"ForeignFutureStruct_{Id}";
        private string Parameters { get; }

        internal CallbackSlot(string callback, int index, TraitMethodMetadata method)
        {
            Method = method;
            Id = $"{callback}_{index}";
            Field = $"m{index}";

            var types = new List<string>();
            var declarations = new List<string>();
            void Add(string type, string name)
            {
                types.Add(type);
                declarations.Add($"{type} {name}");
            }

            Add("ulong", "uniffiHandle");
            for (int i = 0; i < method.Inputs.Count; i++)
                Add(TypeHelper.ToFfiType(method.Inputs[i].Type), CallbackDispatch.Argument(i));
            if (method.IsAsync)
            {
                Add("IntPtr", "uniffiFutureCallback");
                Add("ulong", "uniffiCallbackData");
            }
            Add("IntPtr", "uniffiOutReturn");
            if (!method.IsAsync) Add("UniffiRustCallStatus*", "callStatus");

            Pointer = $"delegate* unmanaged[Cdecl]<{string.Join(", ", types)}, void>";
            Parameters = string.Join(", ", declarations);
        }

        internal CSharpCodeBuilder.Scope BeginImplementation(CSharpCodeBuilder cb)
        {
            cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
            cb.AppendLine("[SkipLocalsInit]");
            return cb.Block($"private static unsafe void {Implementation}({Parameters})");
        }

        internal void EmitResultStruct(CSharpCodeBuilder cb)
        {
            if (!Method.IsAsync) return;
            cb.AppendLine("[StructLayout(LayoutKind.Sequential)]");
            using (cb.Block($"public partial struct {ResultStruct}"))
            {
                if (Method.ReturnType != null)
                    cb.AppendLine($"public {TypeHelper.ToFfiType(Method.ReturnType)} returnValue;");
                cb.AppendLine("public UniffiRustCallStatus callStatus;");
            }
            cb.AppendLine();
        }
    }
}
