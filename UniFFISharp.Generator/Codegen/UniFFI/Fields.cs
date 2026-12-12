using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static ConstructorFields<FieldMetadata> Fields(IReadOnlyList<FieldMetadata> fields) =>
        new(fields, static field => field.DefaultValue != null);

    private static string FieldParameters(IReadOnlyList<FieldMetadata> parameters, string crate, Func<string, string>? resolve)
    {
        var declarations = new List<string>();
        foreach (var field in parameters)
        {
            string value = field.DefaultValue == null ? "" : $" = {field.DefaultValue}";
            declarations.Add($"{TypeHelper.ToCSharpType(field.Type, crate, resolve)} {TypeHelper.ToPascalCase(field.Name)}{value}");
        }
        return string.Join(", ", declarations);
    }

    private static (int Fixed, List<string> Dynamic) FieldSizes(TypeHelper.FixedSizeResolver sizes,
        IEnumerable<FieldMetadata> fields, string receiver, string crate, Func<string, string>? resolve)
    {
        int fixedSize = 0;
        var dynamicSizes = new List<string>();
        foreach (var field in fields)
        {
            if (sizes.TryGetSize(field.Type, out int size))
                fixedSize += size;
            else
                dynamicSizes.Add($"{TypeHelper.ConverterInstance(field.Type, crate, resolve)}.AllocationSize({receiver}.{TypeHelper.ToPascalCase(field.Name)})");
        }
        return (fixedSize, dynamicSizes);
    }

    private static void WriteFields(CSharpCodeBuilder cb, IEnumerable<FieldMetadata> fields, string receiver,
        string crate, Func<string, string>? resolve)
    {
        foreach (var field in fields)
        {
            string property = $"{receiver}.{TypeHelper.ToPascalCase(field.Name)}";
            cb.AppendLine($"{TypeHelper.ConverterWriteExpr(field.Type, property, "stream", crate, resolve)};");
        }
    }

    private static void ReadFields(CSharpCodeBuilder cb, IEnumerable<FieldMetadata> fields,
        string crate, Func<string, string>? resolve)
    {
        foreach (var field in fields)
            cb.AppendLine($"var _{TypeHelper.ToCamelCase(field.Name).TrimStart('@')} = {TypeHelper.ConverterReadExpr(field.Type, "stream", crate, resolve)};");
    }

    private static string NamedArgument(FieldMetadata field) =>
        $"{TypeHelper.ToPascalCase(field.Name)}: _{TypeHelper.ToCamelCase(field.Name).TrimStart('@')}";
}
