using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private readonly partial struct ManagedCall(string crate, Func<string, string>? resolve,
        IReadOnlyList<FnParamMetadata> inputs, bool isAsync)
    {
        private readonly ParameterNames names = ParameterNames.For(inputs, static p => p.Name);
        private string Status => names.Generated("status");
        private string FutureHandle => names.Generated("futureHandle");

        internal void AppendDocs(CSharpCodeBuilder cb, string? doc)
        {
            AppendDocComment(cb, doc);
            for (int i = 0; i < inputs.Count; i++)
                AppendParamComment(cb, names[i], inputs[i].Docstring);
        }

        // Optional arguments belong to a defining declaration. A partial
        // implementation cannot supply them, even for a cancellation token.
        internal string Parameters(bool callback = false, bool includeDefaults = true)
        {
            var declarations = new List<string>();
            for (int i = 0; i < inputs.Count; i++)
            {
                var p = inputs[i];
                string value = !includeDefaults || p.DefaultValue == null ? "" : $" = {p.DefaultValue}";
                declarations.Add($"{TypeHelper.ToCSharpType(p.Type, crate, resolve)} {names[i]}{value}");
            }
            // Foreign callbacks receive no managed cancellation token.
            if (isAsync && !callback)
                declarations.Add(names.CancellationParameter(includeDefaults));
            return string.Join(", ", declarations);
        }

        internal static string MethodName(string name, bool isAsync) =>
            BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(name), isAsync);

        internal (string RawResult, string Declaration) Signature(string name, UniFFIType? result,
            bool callback = false, bool isPartial = false)
        {
            string managed = MethodName(name, isAsync);
            string raw = result == null ? "void" : TypeHelper.ToCSharpType(result, crate, resolve);
            string type = isAsync ? (result == null ? "Task" : $"Task<{raw}>") : raw;
            string modifier = isPartial ? "partial " : "";
            return (raw, $"{modifier}{type} {managed}({Parameters(callback, includeDefaults: !isPartial)})");
        }

        internal string ErrorHandler(UniFFIType? error) => error == null
            ? "NullCallStatusErrorHandler.INSTANCE" : TypeHelper.ConverterInstance(error, crate, resolve);

        private void CheckStatus(CSharpCodeBuilder cb, string errorHandler) =>
            cb.AppendLine($"if (!{Status}.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref {Status}, {errorHandler}, _UniFFILib.Free);");

        private string LiftResult(UniFFIType type, string value) =>
            TypeHelper.IsFfiPrimitive(type) ? value : $"{TypeHelper.ConverterInstance(type, crate, resolve)}.Lift({value})";
    }
}
