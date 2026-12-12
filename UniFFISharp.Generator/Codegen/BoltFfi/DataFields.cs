using System.Collections.Generic;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private enum FieldOwner { Record, DirectRecord, Exception }

    private static ConstructorFields<BoltFfiFieldDecl> Fields(IReadOnlyList<BoltFfiFieldDecl> fields) =>
        new(fields, static field => HasDefault(field.DefaultValue));

    private static string FieldParameterName(BoltFfiFieldDecl field, FieldOwner owner) =>
        owner == FieldOwner.Exception ? ToCamel(field.Name) : ToPascal(field.Name);

    private static string FieldParameters(StringBuilder sb, ConstructorFields<BoltFfiFieldDecl> fields,
        string indent, FieldOwner owner = FieldOwner.Record)
    {
        var parameters = new List<string>(fields.Parameters.Count);
        foreach (var field in fields.Parameters)
        {
            string name = FieldParameterName(field, owner);
            AppendParamComment(sb, name, field.DocComment, indent);
            string marshal = owner == FieldOwner.DirectRecord && field.Type.Kind == BoltFfiTypeKind.Bool
                ? "[field: MarshalAs(UnmanagedType.U1)] " : "";
            parameters.Add(marshal + Parameter(field.Type, name, field.DefaultValue));
        }
        return string.Join(", ", parameters);
    }

    private string ReadVariant(BoltFfiEnumVariant variant, FieldOwner owner, bool alwaysNamed) =>
        Fields(variant.PayloadFields).ReadArguments(
            f => FieldParameterName(f, owner), f => WireReadExpr(f.Type), alwaysNamed);

    private static string WriterParameter(bool byRef) => byRef ? "ref ValueWireWriter writer" : "WireWriter writer";

    private void EmitFieldWrites(StringBuilder sb, List<BoltFfiFieldDecl> fields, string indent,
        bool byRef, string prefix = "")
    {
        foreach (var field in fields)
        {
            string member = prefix + ToPascal(field.Name);
            sb.AppendLine($"{indent}{WireWriteStatement(field.Type, member, isValueWriter: byRef)};");
        }
    }

    private enum ListItem { Direct, Encoded, Tagged }

    // Direct records use the runtime's checked bulk copy. Inline the other
    // fill loops to avoid per-element delegate calls.
    private static void EmitListDecoder(StringBuilder sb, string typeName, ListItem item)
    {
        sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
        sb.AppendLine($"        internal static global::System.Collections.Generic.List<{typeName}> DecodeList(ref WireReader reader)");
        sb.AppendLine("        {");
        if (item == ListItem.Direct)
        {
            sb.AppendLine($"            return reader.ReadUnmanagedList<{typeName}>();");
            sb.AppendLine("        }");
            return;
        }

        sb.AppendLine("            int count = checked((int)reader.ReadU32());");
        sb.AppendLine($"            if (count == 0) return new global::System.Collections.Generic.List<{typeName}>(0);");
        string limit = item == ListItem.Tagged
            ? "(reader.Length - reader.Position) / sizeof(uint)"
            : "reader.Length - reader.Position";
        sb.AppendLine($"            if (count > {limit})");
        sb.AppendLine("            {");
        sb.AppendLine("                throw new global::System.IO.EndOfStreamException($\"Corrupt wire buffer: list count {count} exceeds remaining buffer bytes {reader.Length - reader.Position}\");");
        sb.AppendLine("            }");
        sb.AppendLine($"            var list = new global::System.Collections.Generic.List<{typeName}>(count);");
        sb.AppendLine("            global::System.Runtime.InteropServices.CollectionsMarshal.SetCount(list, count);");
        sb.AppendLine("            var dest = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);");
        sb.AppendLine("            for (int i = 0; i < dest.Length; i++)");
        sb.AppendLine("            {");
        sb.AppendLine("                dest[i] = Decode(ref reader);");
        sb.AppendLine("            }");
        sb.AppendLine("            return list;");
        sb.AppendLine("        }");
    }
}
