using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private enum EnumForm { Flat, Record, NativeUnion, Exception, UniFfiExtension }

    private void EmitEnum(StringBuilder sb, BoltFfiEnumDecl definition, bool codecOnly = false)
    {
        string name = definition.Name.ToPascalCase();
        if (name.Length == 0) return;

        EnumForm form;
        if (UsesUniFfiError(definition, uniffiDefinedErrorEnums)) form = EnumForm.UniFfiExtension;
        else if (IsException(name)) form = EnumForm.Exception;
        else if (definition.IsCStyle) form = EnumForm.Flat;
        else form = useNativeUnions ? EnumForm.NativeUnion : EnumForm.Record;

        new EnumEmitter(this, sb, name, definition, form, codecOnly).Emit();
    }

    private sealed class EnumEmitter(BoltFfiEmitter owner, StringBuilder sb, string name,
        BoltFfiEnumDecl definition, EnumForm form, bool codecOnly)
    {
        private readonly (BoltFfiEnumVariant Value, string Name, long Tag)[] variants = Number(definition);

        // A UniFFI extension calls the existing PascalCase constructor, even for errors.
        private FieldOwner ParameterOwner => form == EnumForm.Exception ? FieldOwner.Exception : FieldOwner.Record;

        private static (BoltFfiEnumVariant, string, long)[] Number(BoltFfiEnumDecl definition)
        {
            // An explicit tag also resets the next implicit value, including after a gap.
            var result = new (BoltFfiEnumVariant, string, long)[definition.Variants.Count];
            long next = 0;
            for (int i = 0; i < result.Length; i++)
            {
                var variant = definition.Variants[i];
                long tag = variant.Discriminant ?? next;
                result[i] = (variant, ToPascal(variant.Name), tag);
                next = tag + 1;
            }
            return result;
        }

        private void Declare()
        {
            if (form != EnumForm.UniFfiExtension) AppendDocComment(sb, definition.DocComment, "    ");
            string header = form switch
            {
                EnumForm.Flat => $"enum {name}",
                EnumForm.NativeUnion => $"partial union {name}({string.Join(", ", variants.Select(v => $"{name}.{v.Name}"))})",
                EnumForm.Exception => $"abstract partial class {name} : UniffiException",
                EnumForm.UniFfiExtension => $"partial class {name}",
                _ => $"abstract partial record {name}"
            };
            sb.AppendLine($"    public {header}");
        }

        internal void Emit()
        {
            if (codecOnly) sb.AppendLine($"    internal static class {CodecName(name)}");
            else Declare();
            sb.AppendLine("    {");
            if (form == EnumForm.Flat)
            {
                foreach (var (v, variantName, tag) in variants)
                {
                    AppendDocComment(sb, v.DocComment, "        ");
                    sb.AppendLine($"        {variantName} = {tag},");
                }
            }
            else
            {
                if (form == EnumForm.Exception)
                {
                    sb.AppendLine($"        protected {name}(string message = \"\") : base(message) {{ }}");
                    sb.AppendLine();
                }
                EmitDecoder();
                if (form != EnumForm.UniFfiExtension) EmitVariants();
            }

            sb.AppendLine("    }");
            sb.AppendLine();
        }

        private string VariantType(string variant) =>
            codecOnly || form is EnumForm.Exception or EnumForm.UniFfiExtension ? $"{name}.{variant}" : variant;

        private void EmitDecoder()
        {
            sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine($"        internal static {name} Decode(ref WireReader reader) =>");
            sb.AppendLine("            reader.ReadU32() switch");
            sb.AppendLine("            {");
            foreach (var (v, variantName, tag) in variants)
            {
                string args = owner.ReadVariant(v, ParameterOwner, alwaysNamed: codecOnly);
                string value = $"new {VariantType(variantName)}({args})";
                if (form == EnumForm.NativeUnion) value = $"new {name}({value})";
                sb.AppendLine($"                {tag} => {value},");
            }
            sb.AppendLine($"                uint tag => throw new global::System.InvalidOperationException($\"Invalid {name} tag: {{tag}}\")");
            sb.AppendLine("            };");
            sb.AppendLine();
            EmitListDecoder(sb, name, ListItem.Tagged);
        }

        private void EmitVariants()
        {
            sb.AppendLine();
            if (codecOnly || form == EnumForm.NativeUnion)
            {
                EmitUnionEncoder(byRef: false);
                EmitUnionEncoder(byRef: true);
                if (codecOnly) return;
            }
            else
            {
                sb.AppendLine($"        internal abstract void Encode({WriterParameter(byRef: false)});");
                sb.AppendLine($"        internal abstract void Encode({WriterParameter(byRef: true)});");
                sb.AppendLine();
            }

            foreach (var (variant, variantName, tag) in variants)
            {
                AppendDocComment(sb, variant.DocComment, "        ");
                string parameters = FieldParameters(sb, Fields(variant.PayloadFields), "        ", ParameterOwner);
                if (form == EnumForm.NativeUnion)
                {
                    sb.AppendLine($"        public sealed partial record {variantName}({parameters});");
                    continue;
                }
                if (form == EnumForm.Exception)
                {
                    BeginException(variant, variantName, parameters);
                }
                else
                {
                    sb.AppendLine($"        public sealed partial record {variantName}({parameters}) : {name}");
                    sb.AppendLine("        {");
                }
                EmitVariantEncoder(variant, tag, byRef: false);
                if (form == EnumForm.Exception && variant.PayloadFields.Count > 0) sb.AppendLine();
                EmitVariantEncoder(variant, tag, byRef: true);
                sb.AppendLine("        }");
                sb.AppendLine();
            }
        }

        private void BeginException(BoltFfiEnumVariant variant, string variantName, string parameters)
        {
            sb.AppendLine($"        public sealed partial class {variantName} : {name}");
            sb.AppendLine("        {");
            if (variant.PayloadFields.Count == 0)
            {
                sb.AppendLine($"            public {variantName}() : base(\"{variantName}\") {{ }}");
                sb.AppendLine($"            public {variantName}(string message) : base(message) {{ }}");
                return;
            }

            foreach (var f in variant.PayloadFields)
            {
                AppendDocComment(sb, f.DocComment, "            ");
                sb.AppendLine($"            public {MapType(f.Type)} {ToPascal(f.Name)} {{ get; }}");
            }
            sb.AppendLine();
            sb.AppendLine($"            public {variantName}({parameters}) : base(\"{variantName}\")");
            sb.AppendLine("            {");
            foreach (var f in variant.PayloadFields)
                sb.AppendLine($"                this.{ToPascal(f.Name)} = {FieldParameterName(f, ParameterOwner)};");
            sb.AppendLine("            }");
            sb.AppendLine();
        }

        private void EmitVariantEncoder(BoltFfiEnumVariant variant, long tag, bool byRef)
        {
            sb.AppendLine("            [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            string signature = $"            internal override void Encode({WriterParameter(byRef)})";
            if (variant.PayloadFields.Count == 0)
            {
                sb.AppendLine($"{signature} => writer.WriteU32({tag});");
                return;
            }

            sb.AppendLine(signature);
            sb.AppendLine("            {");
            sb.AppendLine($"                writer.WriteU32({tag});");
            owner.EmitFieldWrites(sb, variant.PayloadFields, "                ", byRef);
            sb.AppendLine("            }");
        }

        private void EmitUnionEncoder(bool byRef)
        {
            sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine(EncoderSignature(name, byRef, codecOnly));
            sb.AppendLine("        {");
            sb.AppendLine(codecOnly ? "            switch (value)" : "            switch (this)");
            sb.AppendLine("            {");
            foreach (var (variant, variantName, tag) in variants)
            {
                string capture = variant.PayloadFields.Count == 0 ? "" : " v";
                sb.AppendLine($"                case {VariantType(variantName)}{capture}:");
                sb.AppendLine($"                    writer.WriteU32({tag});");
                owner.EmitFieldWrites(sb, variant.PayloadFields, "                    ", byRef, "v.");
                sb.AppendLine("                    break;");
            }
            sb.AppendLine("                default:");
            sb.AppendLine($"                    throw new global::System.InvalidOperationException($\"Unknown {name} variant\");");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
        }
    }
}
