using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private const string EnterHandleCall = "using var __call = new __Call(this);";

    // Only wrappers emitted together can share private implementation details.
    // Custom and imported types keep the existing GetHandle contract.
    private static HashSet<string> FindClassInputs(IReadOnlyList<BoltFfiDecl> declarations,
        IReadOnlyList<BoltFfiDecl> definitions)
    {
        var classes = new HashSet<string>(definitions.Where(d => d.Kind == BoltFfiDeclKind.Class && d.Class != null)
            .Select(d => d.DeclName), StringComparer.Ordinal);
        if (classes.Count != 0)
            classes.IntersectWith(NativeCalls(declarations).SelectMany(f => f.Parameters)
                .Where(p => p.Type.Kind == BoltFfiTypeKind.Class).Select(p => MapType(p.Type)));
        return classes;
    }

    // Both a native class receiver and a callback proxy must outlive a
    // reentrant Dispose. Each owner supplies its own handle ABI and release.
    private static void EmitHandleLifetime(StringBuilder sb, string typeName, string emptyHandle, string release,
        bool classInput = false)
    {
        sb.AppendLine("        private int __active;");
        sb.AppendLine();
        sb.AppendLine("        // The sign bit closes the handle to new calls. The low bits count");
        sb.AppendLine("        // active calls. The final borrower releases a closed handle.");
        string access = classInput ? "internal" : "private";
        sb.AppendLine($"        {access} readonly struct __Call : IDisposable");
        sb.AppendLine("        {");
        sb.AppendLine($"            private readonly {typeName} owner;");
        sb.AppendLine();
        sb.AppendLine($"            internal __Call({typeName} owner)");
        sb.AppendLine("            {");
        sb.AppendLine("                this.owner = owner;");
        sb.AppendLine("                int count;");
        sb.AppendLine("                do");
        sb.AppendLine("                {");
        sb.AppendLine("                    count = global::System.Threading.Volatile.Read(ref owner.__active);");
        sb.AppendLine($"                    if (count < 0 || owner.{emptyHandle})");
        sb.AppendLine($"                        throw new global::System.ObjectDisposedException(nameof({typeName}));");
        sb.AppendLine("                }");
        sb.AppendLine("                while (global::System.Threading.Interlocked.CompareExchange(ref owner.__active, checked(count + 1), count) != count);");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            public void Dispose()");
        sb.AppendLine("            {");
        sb.AppendLine("                if (global::System.Threading.Interlocked.Decrement(ref owner.__active) == int.MinValue)");
        sb.AppendLine("                    owner.__ReleaseHandle();");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        private void __ReleaseHandle()");
        sb.AppendLine("        {");
        sb.AppendLine($"            if ({emptyHandle}) return;");
        sb.AppendLine($"            {release}");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        public void Dispose()");
        sb.AppendLine("        {");
        sb.AppendLine("            if (global::System.Threading.Interlocked.Or(ref __active, int.MinValue) == 0)");
        sb.AppendLine("                __ReleaseHandle();");
        sb.AppendLine("            GC.SuppressFinalize(this);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine($"        ~{typeName}() => Dispose();");
        sb.AppendLine();
    }
}
