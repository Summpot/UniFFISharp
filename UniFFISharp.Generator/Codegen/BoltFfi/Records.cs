using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private void EmitRecord(StringBuilder sb, BoltFfiRecordDecl record, bool codecOnly = false)
    {
        string recordName = record.Name.ToPascalCase();
        if (string.IsNullOrEmpty(recordName)) return;

        var fields = Fields(record.Fields);
        if (codecOnly)
        {
            sb.AppendLine($"    internal static class {CodecName(recordName)}");
        }
        else
        {
            AppendDocComment(sb, record.DocComment, "    ");
            string parameters = FieldParameters(sb, fields, "    ", record.IsDirect ? FieldOwner.DirectRecord : FieldOwner.Record);
            sb.AppendLine("    [StructLayout(LayoutKind.Sequential)]");
            sb.AppendLine($"    public partial record struct {recordName}({parameters})");
        }
        sb.AppendLine("    {");

        // Decode
        sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
        sb.AppendLine("        internal static " + recordName + " Decode(ref WireReader reader)");
        sb.AppendLine("        {");
        if (record.IsDirect)
            sb.AppendLine($"            return reader.ReadUnmanaged<{recordName}>();");
        else
        {
            string args = fields.ReadArguments(f => FieldParameterName(f, FieldOwner.Record),
                f => WireReadExpr(f.Type), alwaysNamed: true);
            sb.AppendLine($"            return new {recordName}({args});");
        }
        sb.AppendLine("        }");

        sb.AppendLine();
        EmitListDecoder(sb, recordName, record.IsDirect ? ListItem.Direct : ListItem.Encoded);

        EmitEncoder(byRef: false);
        EmitEncoder(byRef: true);
        sb.AppendLine("    }");
        sb.AppendLine();

        void EmitEncoder(bool byRef)
        {
            sb.AppendLine();
            sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine(EncoderSignature(recordName, byRef, codecOnly));
            sb.AppendLine("        {");
            if (record.IsDirect)
            {
                string source = codecOnly ? "value" : "this";
                sb.AppendLine($"            writer.WriteUnmanaged({(byRef ? "in " : "")}{source});");
            }
            else
                EmitFieldWrites(sb, record.Fields, "            ", byRef, codecOnly ? "value." : "");
            sb.AppendLine("        }");
        }
    }
}
