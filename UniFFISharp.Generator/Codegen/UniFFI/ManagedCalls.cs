using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private readonly partial struct ManagedCalls(string crate, Func<string, string>? resolve)
    {
        internal string Parameters(IReadOnlyList<FnParamMetadata> inputs, bool cancellation)
        {
            var declarations = new List<string>();
            foreach (var p in inputs)
            {
                string value = p.DefaultValue == null ? "" : $" = {p.DefaultValue}";
                declarations.Add($"{TypeHelper.ToCSharpType(p.Type, crate, resolve)} {TypeHelper.ToCamelCase(p.Name)}{value}");
            }
            if (cancellation) declarations.Add("CancellationToken cancellationToken = default");
            return string.Join(", ", declarations);
        }

        internal (string Name, string RawResult, string Declaration) Signature(string name,
            IReadOnlyList<FnParamMetadata> inputs, UniFFIType? result, bool isAsync, bool callback = false)
        {
            string managed = BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(name), isAsync);
            string raw = result == null ? "void" : TypeHelper.ToCSharpType(result, crate, resolve);
            string type = isAsync ? (result == null ? "Task" : $"Task<{raw}>") : raw;
            // Foreign callbacks receive no managed cancellation token.
            string parameters = Parameters(inputs, cancellation: isAsync && !callback);
            return (managed, raw, $"{type} {managed}({parameters})");
        }

        // Functions and constructors lower inline. Receiver calls stage resources
        // separately so a failed lower or clone can release pending handles.
        internal string Arguments(IReadOnlyList<FnParamMetadata> inputs, bool isAsync)
        {
            var arguments = new List<string>();
            foreach (var p in inputs)
            {
                string name = TypeHelper.ToCamelCase(p.Name);
                arguments.Add(TypeHelper.IsFfiPrimitive(p.Type)
                    ? name : $"{TypeHelper.ConverterInstance(p.Type, crate, resolve)}.Lower({name})");
            }
            if (!isAsync) arguments.Add("ref status");
            return string.Join(", ", arguments);
        }

        internal string ErrorHandler(UniFFIType? error) => error == null
            ? "NullCallStatusErrorHandler.INSTANCE" : TypeHelper.ConverterInstance(error, crate, resolve);

        internal void EmitResult(CSharpCodeBuilder cb, UniFFIType? type, string errorHandler)
        {
            cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
            if (type != null) cb.AppendLine($"return {LiftResult(type, crate, resolve)};");
        }
    }

    private static string LiftResult(UniFFIType type, string crate, Func<string, string>? resolve) =>
        TypeHelper.IsFfiPrimitive(type) ? "res" : $"{TypeHelper.ConverterInstance(type, crate, resolve)}.Lift(res)";

    private static void AppendCallDocs(CSharpCodeBuilder cb, string? doc, IReadOnlyList<FnParamMetadata> inputs)
    {
        AppendDocComment(cb, doc);
        foreach (var input in inputs)
            AppendParamComment(cb, TypeHelper.ToCamelCase(input.Name), input.Docstring);
    }
}
