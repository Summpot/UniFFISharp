using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private void EmitClass(StringBuilder sb, BoltFfiClassDecl classDecl, Dictionary<string, Arbitration.MethodEmissionConfig>? methodConfigs = null)
    {
        string className = classDecl.Name.ToPascalCase();
        if (string.IsNullOrEmpty(className)) return;

        var nextMethod = classDecl.Methods.FirstOrDefault(IsStreamNext);
        var streamItemType = nextMethod?.ReturnType.InnerType;
        string ifaceName = "I" + className.TrimStart('@');
        string inheritance = streamItemType == null
            ? "IDisposable"
            : $"IDisposable, IAsyncEnumerable<{MapType(streamItemType)}>";

        AppendDocComment(sb, classDecl.DocComment, "    ");
        sb.AppendLine($"    public partial interface {ifaceName} : {inheritance}");
        sb.AppendLine("    {");
        foreach (var m in classDecl.Methods)
        {
            var signature = new MethodSignature(m);
            signature.AppendDocumentation(sb, m.IsAsync);
            sb.AppendLine($"        {signature.Declare(ManagedName(m), MapType(m.ReturnType))};");
        }
        sb.AppendLine("    }");
        sb.AppendLine();

        AppendDocComment(sb, classDecl.DocComment, "    ");
        sb.AppendLine($"    public partial class {className} : {ifaceName}, {inheritance}");
        sb.AppendLine("    {");
        sb.AppendLine("        private nint handle;");
        sb.AppendLine();
        sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine("        internal nint GetHandle()");
        sb.AppendLine("        {");
        sb.AppendLine("            nint h = handle;");
        sb.AppendLine("            if (h == 0) ThrowDisposed();");
        sb.AppendLine("            return h;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        [MethodImpl(MethodImplOptions.NoInlining)]");
        sb.AppendLine($"        private static void ThrowDisposed() => throw new global::System.ObjectDisposedException(nameof({className}));");
        sb.AppendLine();
        sb.AppendLine($"        internal {className}(nint handle, bool isHandle)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (handle == 0) throw new global::System.ArgumentException(\"handle must not be zero\", nameof(handle));");
        sb.AppendLine("            this.handle = handle;");
        sb.AppendLine("        }");
        sb.AppendLine();

        // Constructors and static factories
        foreach (var init in classDecl.Initializers)
        {
            string name = ToPascal(init.Name);
            bool isNew = string.Equals(name, "new", StringComparison.OrdinalIgnoreCase);
            if (init.IsAsync || !isNew)
            {
                string factory = isNew ? $"{className}Async" : ManagedName(init);
                EmitMethod(sb, init, CallKind.Initializer, factory, factoryType: className);
                continue;
            }

            var signature = new MethodSignature(init);
            signature.AppendDocumentation(sb, hasCancellation: false);
            var parameters = signature.NativeParameters(this).ToArray();
            string call;
            if (init.HasError || parameters.Any(p => p.RequiresScope))
            {
                string helperName = $"__Create_{init.Symbol}";
                EmitMethod(sb, init, CallKind.Initializer, helperName);
                call = $"{helperName}({string.Join(", ", parameters.Select(p => p.Name))})";
            }
            else
            {
                call = $"NativeMethods.{init.Symbol}({string.Join(", ", parameters.Select(p => p.Argument))})";
            }
            sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
            sb.AppendLine($"        public {className}({signature.Parameters()})");
            sb.AppendLine($"            : this({call}, true)");
            sb.AppendLine("        {");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        foreach (var m in classDecl.Methods)
        {
            // The class must still implement every interface member.
            var config = ManagedConfig(methodConfigs, m, className);
            EmitMethod(sb, m, CallKind.Method, ManagedName(m), isPartial: config?.IsPartial == true);
        }

        if (nextMethod != null && streamItemType != null)
            EmitEnumerator(sb, nextMethod, streamItemType);

        sb.AppendLine("        public void Dispose()");
        sb.AppendLine("        {");
        sb.AppendLine("            nint old = handle;");
        sb.AppendLine("            if (old != 0 && global::System.Threading.Interlocked.CompareExchange(ref handle, 0, old) == old)");
        sb.AppendLine("            {");
        if (!string.IsNullOrEmpty(classDecl.ReleaseSymbol))
        {
            sb.AppendLine($"                NativeMethods.{classDecl.ReleaseSymbol}(old);");
        }
        sb.AppendLine("            }");
        sb.AppendLine("            GC.SuppressFinalize(this);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine($"        ~{className}() => Dispose();");
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private static bool IsStreamNext(BoltFfiFunctionDecl method)
    {
        if (!method.IsAsync || method.Parameters.Count != 0 ||
            method.ReturnType is not { Kind: BoltFfiTypeKind.Option, InnerType: not null })
            return false;
        string name = method.Name.ToString();
        return string.Equals(name, "next", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(name, "next_async", StringComparison.OrdinalIgnoreCase);
    }

    private void EmitEnumerator(StringBuilder sb, BoltFfiFunctionDecl nextMethod, BoltFfiType streamItemType)
    {
        string streamItemCSharpType = MapType(streamItemType);
        string nextMethodName = ManagedName(nextMethod);

        sb.AppendLine("        /// <summary>");
        sb.AppendLine($"        /// Returns an async enumerator that iterates through the {streamItemCSharpType} stream.");
        sb.AppendLine("        /// </summary>");
        sb.AppendLine("        /// <param name=\"cancellationToken\">A token that may be used to cancel the read operation.</param>");
        sb.AppendLine($"        public async IAsyncEnumerator<{streamItemCSharpType}> GetAsyncEnumerator(CancellationToken cancellationToken = default)");
        sb.AppendLine("        {");
        sb.AppendLine("            while (!cancellationToken.IsCancellationRequested)");
        sb.AppendLine("            {");
        sb.AppendLine($"                var item = await {nextMethodName}(cancellationToken).ConfigureAwait(false);");
        bool value = IsValueType(streamItemType);
        sb.AppendLine(value ? "                if (!item.HasValue)" : "                if (item is null)");
        sb.AppendLine("                {");
        sb.AppendLine("                    yield break;");
        sb.AppendLine("                }");
        sb.AppendLine(value ? "                yield return item.Value;" : "                yield return item;");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            cancellationToken.ThrowIfCancellationRequested();");
        sb.AppendLine("        }");
        sb.AppendLine();
    }
}
