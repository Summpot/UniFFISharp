using System;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private static void EmitStreamImports(BoltFfiStreamDecl stream, Action<string, string, string> import)
    {
        import(stream.SubscribeSymbol, "ulong", "");
        import(stream.PopBatchSymbol, "FfiBuf", "ulong subscription, nuint maxCount");
        import(stream.WaitSymbol, "int", "ulong subscription, int timeoutMs");
        import(stream.PollSymbol, "int", "ulong subscription");
        import(stream.UnsubscribeSymbol, "void", "ulong subscription");
        import(stream.FreeSymbol, "void", "ulong subscription");
    }

    private void EmitStream(StringBuilder sb, BoltFfiStreamDecl stream)
    {
        string mName = stream.Name.ToPascalCase();
        string itemType = MapType(stream.ItemType);
        string decodeArrayExpr = stream.ItemType switch
        {
            var type when IsBlittablePrimitive(type) => $"reader.ReadUnmanagedArray<{itemType}>()",
            { Kind: BoltFfiTypeKind.String } => "reader.ReadStringArray()",
            { Kind: BoltFfiTypeKind.Record, IsDirectRecord: true } type =>
                $"reader.ReadUnmanagedArray<{QualifyType(type)}>()",
            var type => $"reader.ReadArray(static (ref WireReader r) => {WireReadExpr(type, "r")})"
        };

        AppendDocComment(sb, stream.DocComment, "        ");
        AppendParamComment(sb, "cancellationToken", "A token to monitor for cancellation requests.", "        ");
        sb.AppendLine($"        public static IAsyncEnumerable<{itemType}> {mName}(CancellationToken cancellationToken = default)");
        sb.AppendLine("        {");
        sb.AppendLine("            return BoltFfiStreamHelper.ReadAll(");
        sb.AppendLine($"                static () => NativeMethods.{stream.SubscribeSymbol}(),");
        sb.AppendLine("                static (sub, max) =>");
        sb.AppendLine("                {");
        sb.AppendLine($"                    var buf = NativeMethods.{stream.PopBatchSymbol}(sub, max);");
        sb.AppendLine("                    try");
        sb.AppendLine("                    {");
        sb.AppendLine("                        var reader = new WireReader(buf);");
        sb.AppendLine($"                        return {decodeArrayExpr};");
        sb.AppendLine("                    }");
        sb.AppendLine("                    finally");
        sb.AppendLine("                    {");
        sb.AppendLine("                        if (buf.ptr != 0) NativeMethods.boltffi_free_buf(buf);");
        sb.AppendLine("                    }");
        sb.AppendLine("                },");
        sb.AppendLine($"                static (sub, timeout) => NativeMethods.{stream.WaitSymbol}(sub, timeout),");
        sb.AppendLine($"                static (sub) => NativeMethods.{stream.UnsubscribeSymbol}(sub),");
        sb.AppendLine($"                static (sub) => NativeMethods.{stream.FreeSymbol}(sub),");
        sb.AppendLine("                batchSize: 64,");
        sb.AppendLine("                waitTimeoutMs: 100,");
        sb.AppendLine("                cancellationToken: cancellationToken);");
        sb.AppendLine("        }");
        sb.AppendLine();
    }
}
