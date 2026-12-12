using System;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    // A null owner denotes a free export. Keep the receiver and its interface
    // in sync without searching every declaration for each class.
    private readonly ILookup<string?, BoltFfiStreamDecl> streams = decls
        .Where(d => d.Kind == BoltFfiDeclKind.Stream && d.Stream != null)
        .Select(d => d.Stream!).ToLookup(s => s.Owner?.CustomTypeName);

    private static void EmitStreamImports(BoltFfiStreamDecl stream, Action<string, string, string> import)
    {
        import(stream.SubscribeSymbol, "ulong", stream.Owner == null ? "" : "ulong handle");
        if (stream.Batch == StreamBatch.Direct)
            import(stream.PopBatchSymbol, "nuint", "ulong subscription, nint output, nuint capacity");
        else
            import(stream.PopBatchSymbol, "FfiBuf", "ulong subscription, nuint maxCount");
        if (stream.Batch == StreamBatch.Legacy)
        {
            import(stream.WaitSymbol, "int", "ulong subscription, int timeoutMs");
            import(stream.PollSymbol, "int", "ulong subscription");
        }
        else import(stream.WaitSymbol, "int", "ulong subscription, uint timeoutMs");
        import(stream.UnsubscribeSymbol, "void", "ulong subscription");
        import(stream.FreeSymbol, "void", "ulong subscription");
    }

    private static string StreamSignature(BoltFfiStreamDecl stream) =>
        $"IAsyncEnumerable<{MapType(stream.ItemType)}> {stream.Name.ToPascalCase()}(CancellationToken cancellationToken = default)";

    private void EmitStream(StringBuilder sb, BoltFfiStreamDecl stream)
    {
        string modifier = stream.Owner == null ? "static " : "";
        AppendDocComment(sb, stream.DocComment, "        ");
        AppendParamComment(sb, "cancellationToken", "A token to monitor for cancellation requests.", "        ");
        sb.AppendLine($"        public {modifier}{StreamSignature(stream)}");
        sb.AppendLine("        {");
        sb.AppendLine("            return BoltFfiStreamHelper.ReadAll(");
        if (stream.Owner == null)
            sb.AppendLine($"                static () => NativeMethods.{stream.SubscribeSymbol}(),");
        else
        {
            // The native subscription owns a separate Arc after Subscribe returns.
            sb.AppendLine("                () =>");
            sb.AppendLine("                {");
            sb.AppendLine($"                    {EnterHandleCall}");
            sb.AppendLine($"                    return NativeMethods.{stream.SubscribeSymbol}(unchecked((ulong)(nuint)GetHandle()));");
            sb.AppendLine("                },");
        }
        sb.AppendLine("                static (sub, max) =>");
        sb.AppendLine("                {");
        if (stream.Batch == StreamBatch.Direct) EmitDirectBatch(sb, stream);
        else EmitBufferedBatch(sb, stream);
        sb.AppendLine("                },");
        string timeout = stream.Batch == StreamBatch.Legacy ? "timeout" : "checked((uint)timeout)";
        sb.AppendLine($"                static (sub, timeout) => NativeMethods.{stream.WaitSymbol}(sub, {timeout}),");
        sb.AppendLine($"                static (sub) => NativeMethods.{stream.UnsubscribeSymbol}(sub),");
        sb.AppendLine($"                static (sub) => NativeMethods.{stream.FreeSymbol}(sub),");
        sb.AppendLine("                batchSize: 64,");
        sb.AppendLine("                waitTimeoutMs: 100,");
        sb.AppendLine("                cancellationToken: cancellationToken);");
        sb.AppendLine("        }");
        sb.AppendLine();
    }

    private static void EmitDirectBatch(StringBuilder sb, BoltFfiStreamDecl stream)
    {
        string itemType = MapType(stream.ItemType);
        // Native code writes up to max elements. Validate the declared stride
        // before passing a pinned array to Rust.
        sb.AppendLine($"                    if (global::System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<{itemType}>() ||");
        sb.AppendLine($"                        global::System.Runtime.CompilerServices.Unsafe.SizeOf<{itemType}>() != {stream.ItemSize})");
        sb.AppendLine("                        throw new global::System.IO.InvalidDataException(\"Invalid BoltFFI stream item layout.\");");
        sb.AppendLine($"                    var items = new {itemType}[checked((int)max)];");
        sb.AppendLine("                    nuint count;");
        sb.AppendLine("                    unsafe");
        sb.AppendLine("                    {");
        sb.AppendLine($"                        fixed ({itemType}* ptr = items)");
        sb.AppendLine($"                            count = NativeMethods.{stream.PopBatchSymbol}(sub, (nint)ptr, max);");
        sb.AppendLine("                    }");
        sb.AppendLine("                    if (count > max) throw new global::System.IO.InvalidDataException(\"Invalid BoltFFI stream batch count.\");");
        sb.AppendLine("                    if (count != max) global::System.Array.Resize(ref items, (int)count);");
        sb.AppendLine("                    return items;");
    }

    private void EmitBufferedBatch(StringBuilder sb, BoltFfiStreamDecl stream)
    {
        string itemType = MapType(stream.ItemType);
        string decodeArrayExpr = stream.ItemType switch
        {
            var type when IsBlittablePrimitive(type) => $"reader.ReadUnmanagedArray<{itemType}>()",
            { Kind: BoltFfiTypeKind.String } => "reader.ReadStringArray()",
            { Kind: BoltFfiTypeKind.Record, IsDirectRecord: true } type =>
                $"reader.ReadUnmanagedArray<{QualifyType(type)}>()",
            var type => $"reader.ReadArray(static (ref WireReader r) => {WireReadExpr(type, "r")})"
        };

        sb.AppendLine($"                    var buf = NativeMethods.{stream.PopBatchSymbol}(sub, max);");
        sb.AppendLine("                    try");
        sb.AppendLine("                    {");
        if (stream.Batch == StreamBatch.Encoded)
            sb.AppendLine($"                        if (buf.len == 0) return global::System.Array.Empty<{itemType}>();");
        sb.AppendLine("                        var reader = new WireReader(buf);");
        sb.AppendLine($"                        return {decodeArrayExpr};");
        sb.AppendLine("                    }");
        sb.AppendLine("                    finally");
        sb.AppendLine("                    {");
        sb.AppendLine("                        if (buf.ptr != 0) NativeMethods.boltffi_free_buf(buf);");
        sb.AppendLine("                    }");
    }
}
