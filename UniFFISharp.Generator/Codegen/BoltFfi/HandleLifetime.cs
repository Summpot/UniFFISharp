using System.Text;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private const string EnterHandleCall = "using var __call = new __Call(this);";

    // Both a native class receiver and a callback proxy must outlive a
    // reentrant Dispose. Each owner supplies its own handle ABI and release.
    private static void EmitHandleLifetime(StringBuilder sb, string typeName, string emptyHandle, string release)
    {
        sb.AppendLine("        private int __active;");
        sb.AppendLine();
        sb.AppendLine("        // The sign bit closes the handle to new calls. The low bits count");
        sb.AppendLine("        // active calls. The final borrower releases a closed handle.");
        sb.AppendLine("        private readonly struct __Call : IDisposable");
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
