using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private void EmitRecord(StringBuilder sb, BoltFfiRecordDecl record)
    {
        string recordName = record.Name.ToPascalCase();
        if (string.IsNullOrEmpty(recordName)) return;

        var fields = Fields(record.Fields);
        AppendDocComment(sb, record.DocComment, "    ");
        string parameters = FieldParameters(sb, fields, "    ", record.IsDirect ? FieldOwner.DirectRecord : FieldOwner.Record);
        sb.AppendLine("    [StructLayout(LayoutKind.Sequential)]");
        sb.AppendLine($"    public partial record struct {recordName}({parameters})");
        sb.AppendLine("    {");

        // Decode
        sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
        sb.AppendLine("        internal static " + recordName + " Decode(ref WireReader reader)");
        sb.AppendLine("        {");
        if (record.IsDirect)
            sb.AppendLine($"            return reader.ReadUnmanaged<{recordName}>();");
        else
        {
            foreach (var f in record.Fields)
            {
                sb.AppendLine($"            var {ToCamel(f.Name)} = {WireReadExpr(f.Type)};");
            }
            var consArgs = fields.Parameters.Select(f => $"{ToPascal(f.Name)}: {ToCamel(f.Name)}");
            sb.AppendLine($"            return new {recordName}({string.Join(", ", consArgs)});");
        }
        sb.AppendLine("        }");

        sb.AppendLine();
        EmitListDecoder(sb, recordName, record.IsDirect);

        EmitEncoder(byRef: false);
        EmitEncoder(byRef: true);
        sb.AppendLine("    }");
        sb.AppendLine();

        void EmitEncoder(bool byRef)
        {
            sb.AppendLine();
            sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine($"        internal void Encode({WriterParameter(byRef)})");
            sb.AppendLine("        {");
            if (record.IsDirect)
                sb.AppendLine(byRef ? "            writer.WriteUnmanaged(in this);" : "            writer.WriteUnmanaged(this);");
            else
                EmitFieldWrites(sb, record.Fields, "            ", byRef);
            sb.AppendLine("        }");
        }
    }
}
