using System.Collections.Generic;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private HashSet<string>? requestedCodecs;
    private Queue<BoltFfiDecl>? pendingCodecs;

    private static string CodecName(string name) => "__BoltFfiCodec" + name;

    private string? SharedCodec(BoltFfiType type)
    {
        if (sharedData == null) return null;
        string name = MapType(type);
        if (!sharedData.TryGetValue(name, out var decl)) return null;
        if (type.Kind == BoltFfiTypeKind.Enum && IsException(name)) return null;

        if ((requestedCodecs ??= new()).Add(name))
            (pendingCodecs ??= new()).Enqueue(decl);
        return CodecName(name);
    }

    private void EmitSharedCodecs(StringBuilder sb)
    {
        // Writing one codec may request a nested codec. Discover them in use
        // order and emit each once, including for recursive data types.
        while (pendingCodecs?.Count > 0)
        {
            var decl = pendingCodecs.Dequeue();
            if (decl.Record != null) EmitRecord(sb, decl.Record, codecOnly: true);
            else if (decl.Enum != null) EmitEnum(sb, decl.Enum, codecOnly: true);
        }
    }

    private static string EncoderSignature(string name, bool byRef, bool codecOnly) => codecOnly
        ? $"        internal static void Encode({name} value, {WriterParameter(byRef)})"
        : $"        internal void Encode({WriterParameter(byRef)})";
}
