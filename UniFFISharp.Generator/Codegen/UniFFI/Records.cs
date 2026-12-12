using System;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateRecord(CSharpCodeBuilder cb, FixedSizeResolver sizes, RecordMetadata rec,
        string crateNorm, Func<string, string>? namespaceResolver, CodeGeneratorOptions options)
    {
        string recordName = TypeHelper.ToPascalCase(rec.Name);
        bool suppressDecl = IsTypeSuppressed(options, rec.Name, recordName);
        var orderedFields = Fields(rec.Fields).Parameters;

        if (!suppressDecl)
        {
            // Record Declaration
            AppendDocComment(cb, rec.Docstring);
            foreach (var field in orderedFields)
            {
                AppendParamComment(cb, TypeHelper.ToPascalCase(field.Name), field.Docstring);
            }

            string parameters = FieldParameters(orderedFields, crateNorm, namespaceResolver);
            cb.AppendLine("[StructLayout(LayoutKind.Sequential)]");
            cb.AppendLine($"public partial record struct {recordName}({parameters});");
            cb.AppendLine();
        }

        // Record Converter
        using (cb.Block($"public sealed partial class FfiConverterType{recordName} : FfiConverterRustBuffer<{recordName}>"))
        {
            BufferConverterMembers(cb, $"FfiConverterType{recordName}");
            cb.AppendLine();

            var (size, isFixed) = FieldSize(sizes, rec.Fields, "value", crateNorm, namespaceResolver);
            if (!isFixed) cb.AppendLine("[SkipLocalsInit]");
            cb.AppendLine($"public override int AllocationSize({recordName} value) => {size};");
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override void Write({recordName} value, ref BigEndianStream stream)"))
            {
                WriteFields(cb, rec.Fields, "value", crateNorm, namespaceResolver);
            }
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override {recordName} Read(ref BigEndianStream stream)"))
            {
                ReadFields(cb, rec.Fields, crateNorm, namespaceResolver);
                cb.AppendLine($"return new {recordName}(");
                cb.Indent();
                for (int i = 0; i < orderedFields.Count; i++)
                {
                    string comma = (i < orderedFields.Count - 1) ? "," : "";
                    cb.AppendLine($"{NamedArgument(orderedFields[i])}{comma}");
                }
                cb.Unindent();
                cb.AppendLine(");");
            }
        }
        cb.AppendLine();
    }
}
