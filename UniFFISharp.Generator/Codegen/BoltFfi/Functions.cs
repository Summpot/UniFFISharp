using System.Collections.Generic;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private void EmitPublicMethods(
        StringBuilder sb,
        string cratePascal,
        Dictionary<string, Arbitration.MethodEmissionConfig>? methodConfigs = null)
    {
        var funcsToEmit = new List<(BoltFfiFunctionDecl func, bool isPartial)>();
        var streamsToEmit = new List<BoltFfiStreamDecl>();
        var constantsToEmit = new List<BoltFfiConstantDecl>();

        foreach (var decl in decls)
        {
            if (decl.Kind == BoltFfiDeclKind.Function && decl.Function != null)
            {
                var func = decl.Function;
                var config = ManagedConfig(methodConfigs, func);
                if (config?.EmitMethod != false)
                    funcsToEmit.Add((func, config?.IsPartial == true));
            }
            else if (decl.Kind == BoltFfiDeclKind.Stream && decl.Stream != null)
            {
                streamsToEmit.Add(decl.Stream);
            }
            else if (decl.Kind == BoltFfiDeclKind.Constant && decl.Constant != null)
            {
                constantsToEmit.Add(decl.Constant);
            }
        }

        if (funcsToEmit.Count == 0 && streamsToEmit.Count == 0 && constantsToEmit.Count == 0) return;

        sb.AppendLine($"    public static partial class {BindingNames.MethodsClass(cratePascal)}");
        sb.AppendLine("    {");

        // Emit Constants
        foreach (var constant in constantsToEmit)
        {
            string cName = constant.Name.ToPascalCase();
            string cType = MapType(constant.Type);
            AppendDocComment(sb, constant.DocComment, "        ");
            sb.AppendLine($"        public const {cType} {cName} = {constant.ValueLiteral};");
            sb.AppendLine();
        }

        // Emit Functions
        foreach (var (func, isPartial) in funcsToEmit)
        {
            EmitMethod(sb, func, CallKind.Function, ManagedName(func), isPartial: isPartial);
        }

        foreach (var stream in streamsToEmit) EmitStream(sb, stream);
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private void EmitStream(StringBuilder sb, BoltFfiStreamDecl stream)
    {
        string mName = stream.Name.ToPascalCase();
        string itemType = MapType(stream.ItemType);
        string decodeArrayExpr;
        if (IsBlittablePrimitive(stream.ItemType))
        {
            decodeArrayExpr = $"reader.ReadUnmanagedArray<{itemType}>()";
        }
        else if (stream.ItemType.Kind == BoltFfiTypeKind.String)
        {
            decodeArrayExpr = "reader.ReadStringArray()";
        }
        else if (stream.ItemType.Kind == BoltFfiTypeKind.Record && stream.ItemType.IsDirectRecord)
        {
            decodeArrayExpr = $"reader.ReadUnmanagedArray<{QualifyType(stream.ItemType)}>()";
        }
        else
        {
            decodeArrayExpr = $"reader.ReadArray(static (ref WireReader r) => {WireReadExpr(stream.ItemType, "r")})";
        }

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
