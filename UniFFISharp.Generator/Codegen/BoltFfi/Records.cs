using System.Collections.Generic;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private HashSet<string>? requestedCodecs;
    private Queue<BoltFfiRecordDecl>? pendingCodecs;

    private static string CodecName(string name) => "__BoltFfiCodec" + name;

    private string? SharedCodec(BoltFfiType type)
    {
        if (sharedRecords == null || type.Kind != BoltFfiTypeKind.Record) return null;
        string name = MapType(type);
        if (!sharedRecords.TryGetValue(name, out var record)) return null;

        if ((requestedCodecs ??= new()).Add(name))
            (pendingCodecs ??= new()).Enqueue(record);
        return CodecName(name);
    }

    private void EmitSharedCodecs(StringBuilder sb)
    {
        // Writing one codec may request a nested codec. Discover them in use
        // order and emit each once, including for recursive record graphs.
        while (pendingCodecs?.Count > 0)
            EmitRecord(sb, pendingCodecs.Dequeue(), codecOnly: true);
    }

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
            sb.AppendLine(codecOnly
                ? $"        internal static void Encode({recordName} value, {WriterParameter(byRef)})"
                : $"        internal void Encode({WriterParameter(byRef)})");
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
