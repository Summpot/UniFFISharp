using System.Collections.Generic;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private static ConstructorFields<BoltFfiFieldDecl> Fields(IReadOnlyList<BoltFfiFieldDecl> fields) =>
        new(fields, static field => field.DefaultValue != null);

    private string ReadVariant(BoltFfiEnumVariant variant, bool ownException = false) =>
        Fields(variant.PayloadFields).ReadArguments(
            f => ownException ? ToCamel(f.Name) : ToPascal(f.Name), f => WireReadExpr(f.Type));

    // Inline the checked fill loop in the generated type to avoid a delegate per element.
    private static void EmitListDecoder(StringBuilder sb, string typeName, bool direct = false)
    {
        sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
        sb.AppendLine($"        internal static global::System.Collections.Generic.List<{typeName}> DecodeList(ref WireReader reader)");
        sb.AppendLine("        {");
        sb.AppendLine("            int count = checked((int)reader.ReadU32());");
        sb.AppendLine($"            if (count == 0) return new global::System.Collections.Generic.List<{typeName}>(0);");
        sb.AppendLine("            if (count > reader.Length - reader.Position)");
        sb.AppendLine("            {");
        sb.AppendLine("                throw new global::System.IO.EndOfStreamException($\"Corrupt wire buffer: list count {count} exceeds remaining buffer bytes {reader.Length - reader.Position}\");");
        sb.AppendLine("            }");
        sb.AppendLine($"            var list = new global::System.Collections.Generic.List<{typeName}>(count);");
        sb.AppendLine("            global::System.Runtime.InteropServices.CollectionsMarshal.SetCount(list, count);");
        sb.AppendLine("            var dest = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);");
        sb.AppendLine("            for (int i = 0; i < dest.Length; i++)");
        sb.AppendLine("            {");
        sb.AppendLine(direct ? $"                dest[i] = reader.ReadUnmanaged<{typeName}>();" : "                dest[i] = Decode(ref reader);");
        sb.AppendLine("            }");
        sb.AppendLine("            return list;");
        sb.AppendLine("        }");
    }
}
