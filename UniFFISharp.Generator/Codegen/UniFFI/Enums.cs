using System;
using System.Linq;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private sealed class EnumEmitter(CSharpCodeBuilder cb, TypeHelper.FixedSizeResolver sizes, EnumMetadata enm,
        string crateNorm, Func<string, string>? namespaceResolver, CodeGeneratorOptions options)
    {
        private readonly string enumName = TypeHelper.ToPascalCase(enm.Name);
        // The managed flat enum starts at zero. Every UniFFI wire tag starts at one.
        private readonly (VariantMetadata Value, string Name, int Tag)[] variants =
            enm.Variants.Select((v, i) => (v, TypeHelper.ToPascalCase(v.Name), i + 1)).ToArray();

        internal void Emit()
        {
            bool flat = enm.IsFlat;
            if (enm.IsError || !IsTypeSuppressed(options, enm.Name, enumName))
            {
                AppendDocComment(cb, enm.Docstring);
                if (flat) DeclareFlat();
                else if (enm.Shape == EnumShape.ErrorFlat) DeclareFlatError();
                else if (enm.Shape == EnumShape.ErrorComplex) DeclareComplexError();
                else DeclareData();
                cb.AppendLine();
            }

            string handler = enm.IsError ? $", CallStatusErrorHandler<{enumName}>" : "";
            using (cb.Block($"public sealed partial class FfiConverterType{enumName} : FfiConverterRustBuffer<{enumName}>{handler}"))
            {
                BufferConverterMembers(cb, $"FfiConverterType{enumName}");
                if (!flat) cb.AppendLine();
                if (flat) FlatConverter();
                else if (enm.Shape == EnumShape.ErrorFlat) FlatErrorConverter();
                else PayloadConverter();
            }
            cb.AppendLine();
        }

        private void DeclareFlat()
        {
            using (cb.Block($"public enum {enumName}"))
            {
                for (int i = 0; i < variants.Length; i++)
                {
                    var (v, name, _) = variants[i];
                    string comma = i < variants.Length - 1 ? "," : "";
                    AppendDocComment(cb, v.Docstring);
                    cb.AppendLine($"{name} = {i}{comma}");
                }
            }
        }

        private void DeclareFlatError()
        {
            using (cb.Block($"public partial class {enumName} : UniffiException"))
            {
                cb.AppendLine($"public {enumName}(string message) : base(message) {{ }}");
                cb.AppendLine();
                foreach (var (v, vName, _) in variants)
                {
                    AppendDocComment(cb, v.Docstring);
                    cb.AppendLine($"public partial class {vName} : {enumName} {{ public {vName}(string message = \"\") : base(message) {{ }} }}");
                }
            }
        }

        private void DeclareComplexError()
        {
            using (cb.Block($"public abstract partial class {enumName} : UniffiException"))
            {
                cb.AppendLine($"private {enumName}(string message = \"\") : base(message) {{ }}");
                cb.AppendLine();
                foreach (var (v, vName, _) in variants)
                {
                    AppendDocComment(cb, v.Docstring);
                    if (v.Fields.Count == 0)
                    {
                        cb.AppendLine($"public sealed partial class {vName} : {enumName} {{ public {vName}() : base(\"{vName}\") {{ }} }}");
                    }
                    else
                    {
                        string parameters = FieldParameters(Fields(v.Fields).Parameters, crateNorm, namespaceResolver);
                        using (cb.Block($"public sealed partial class {vName} : {enumName}"))
                        {
                            foreach (var f in v.Fields)
                            {
                                cb.AppendLine($"public {TypeHelper.ToCSharpType(f.Type, crateNorm, namespaceResolver)} {TypeHelper.ToPascalCase(f.Name)} {{ get; }}");
                            }
                            cb.AppendLine();
                            using (cb.Block($"public {vName}({parameters}) : base(\"{vName}\")"))
                            {
                                foreach (var f in v.Fields)
                                {
                                    cb.AppendLine($"this.{TypeHelper.ToPascalCase(f.Name)} = {TypeHelper.ToPascalCase(f.Name)};");
                                }
                            }
                        }
                    }
                }
            }
        }

        private void DeclareData()
        {
            bool native = options.EffectiveUseNativeUnions;
            string declaration = native
                ? $"public partial union {enumName}({string.Join(", ", variants.Select(v => $"{enumName}.{v.Name}"))})"
                : $"public abstract partial record {enumName}";
            using (cb.Block(declaration))
            {
                if (!native)
                {
                    cb.AppendLine($"private {enumName}() {{ }}");
                    cb.AppendLine();
                }
                string parent = native ? "" : $" : {enumName}";
                foreach (var (variant, name, _) in variants)
                {
                    AppendDocComment(cb, variant.Docstring);
                    string parameters = FieldParameters(Fields(variant.Fields).Parameters, crateNorm, namespaceResolver);
                    cb.AppendLine($"public sealed partial record {name}({parameters}){parent};");
                }
            }
        }

        private void FlatConverter()
        {
            cb.AppendLine($"public override int AllocationSize({enumName} value) => 4;");
            using (cb.Block($"public override void Write({enumName} value, ref BigEndianStream stream)"))
            {
                using (cb.Block("switch (value)"))
                {
                    foreach (var (_, vName, tag) in variants)
                    {
                        cb.AppendLine($"case {enumName}.{vName}: stream.WriteInt32({tag}); break;");
                    }
                    cb.AppendLine("default: throw new global::System.ArgumentOutOfRangeException(nameof(value), value, null);");
                }
            }
            using (cb.Block($"public override {enumName} Read(ref BigEndianStream stream)"))
            {
                cb.AppendLine("int tag = stream.ReadInt32();");
                using (cb.Block("return tag switch", ";"))
                {
                    foreach (var (_, vName, tag) in variants)
                    {
                        cb.AppendLine($"{tag} => {enumName}.{vName},");
                    }
                    cb.AppendLine($"_ => throw new global::System.ArgumentOutOfRangeException(nameof(stream), $\"Unexpected tag {{tag}} for enum {enumName}\")");
                }
            }
        }

        private void FlatErrorConverter()
        {
            using (cb.Block($"public override int AllocationSize({enumName} value)"))
            {
                cb.AppendLine("return 4 + FfiConverterString.INSTANCE.AllocationSize(value.Message);");
            }
            cb.AppendLine();
            using (cb.Block($"public override void Write({enumName} value, ref BigEndianStream stream)"))
            {
                using (cb.Block("switch (value)"))
                {
                    foreach (var (_, vName, tag) in variants)
                    {
                        using (cb.Block($"case {enumName}.{vName}:"))
                        {
                            cb.AppendLine($"stream.WriteInt32({tag});");
                            cb.AppendLine("FfiConverterString.INSTANCE.Write(value.Message, ref stream);");
                            cb.AppendLine("break;");
                        }
                    }
                    using (cb.Block("default:"))
                    {
                        cb.AppendLine($"throw new InternalException($\"Unknown error variant: {{value}}\");");
                    }
                }
            }
            cb.AppendLine();
            using (cb.Block($"public override {enumName} Read(ref BigEndianStream stream)"))
            {
                cb.AppendLine("int tag = stream.ReadInt32();");
                cb.AppendLine("string msg = FfiConverterString.INSTANCE.Read(ref stream);");
                using (cb.Block("return tag switch", ";"))
                {
                    foreach (var (_, vName, tag) in variants)
                    {
                        cb.AppendLine($"{tag} => new {enumName}.{vName}(msg),");
                    }
                    cb.AppendLine($"_ => throw new InternalException($\"Unknown error tag: {{tag}}\")");
                }
            }
        }

        private void PayloadConverter()
        {
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override int AllocationSize({enumName} value)"))
            {
                if (enm.IsError) ErrorSizes();
                else DataSizes();
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override void Write({enumName} value, ref BigEndianStream stream)"))
            using (cb.Block("switch (value)"))
            {
                foreach (var (variant, name, tag) in variants)
                {
                    string binding = variant.Fields.Count == 0 ? "" : " v";
                    using (cb.Block($"case {enumName}.{name}{binding}:"))
                    {
                        cb.AppendLine($"stream.WriteInt32({tag});");
                        WriteFields(cb, variant.Fields, "v", crateNorm, namespaceResolver);
                        cb.AppendLine("break;");
                    }
                }
            }
            cb.AppendLine();
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"public override {enumName} Read(ref BigEndianStream stream)"))
            {
                cb.AppendLine("int tag = stream.ReadInt32();");
                using (cb.Block("switch (tag)"))
                {
                    foreach (var (variant, name, tag) in variants)
                    {
                        using (cb.Block($"case {tag}:"))
                        {
                            var fields = Fields(variant.Fields);
                            string args;
                            if (enm.IsError)
                            {
                                args = fields.ReadArguments(f => TypeHelper.ToPascalCase(f.Name),
                                    f => TypeHelper.ConverterReadExpr(f.Type, "stream", crateNorm, namespaceResolver));
                            }
                            else
                            {
                                ReadFields(cb, variant.Fields, crateNorm, namespaceResolver);
                                args = string.Join(", ", fields.Parameters.Select(NamedArgument));
                            }
                            string value = $"new {enumName}.{name}({args})";
                            if (!enm.IsError && options.EffectiveUseNativeUnions) value = $"new {enumName}({value})";
                            cb.AppendLine($"return {value};");
                        }
                    }
                    using (cb.Block("default:"))
                    {
                        string label = enm.IsError ? "error tag" : "tag";
                        cb.AppendLine($"throw new InternalException($\"Unknown {label}: {{tag}}\");");
                    }
                }
            }
        }

        private void ErrorSizes()
        {
            cb.AppendLine("int size = 4;");
            using (cb.Block("switch (value)"))
            {
                foreach (var (variant, name, _) in variants)
                {
                    using (cb.Block($"case {enumName}.{name} v:"))
                    {
                        var (fixedSize, dynamicSizes) = FieldSizes(sizes, variant.Fields, "v", crateNorm, namespaceResolver);
                        foreach (string term in dynamicSizes) cb.AppendLine($"size += {term};");
                        if (fixedSize > 0) cb.AppendLine($"size += {fixedSize};");
                        cb.AppendLine("break;");
                    }
                }
            }
            cb.AppendLine("return size;");
        }

        private void DataSizes()
        {
            using (cb.Block("return value switch", ";"))
            {
                foreach (var (variant, name, _) in variants)
                {
                    if (variant.Fields.Count == 0)
                    {
                        cb.AppendLine($"{enumName}.{name} => 4,");
                        continue;
                    }
                    var (fixedSize, dynamicSizes) = FieldSizes(sizes, variant.Fields, "v", crateNorm, namespaceResolver);
                    string extra = dynamicSizes.Count == 0 ? "" : " + " + string.Join(" + ", dynamicSizes);
                    cb.AppendLine($"{enumName}.{name} v => {4 + fixedSize}{extra},");
                }
                cb.AppendLine("_ => 4");
            }
        }
    }
}
