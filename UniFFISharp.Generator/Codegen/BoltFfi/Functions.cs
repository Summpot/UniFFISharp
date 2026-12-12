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
}
