using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private const string EnterProxyCall = "            using var __call = new __Call(this);";

    private static void EmitCallbackProxy(StringBuilder sb, string ifaceName, string proxyName,
        string bridgeName, CallbackMethod[] methods)
    {
        sb.AppendLine($"    public sealed unsafe class {proxyName} : {ifaceName}, IDisposable");
        sb.AppendLine("    {");
        sb.AppendLine("        private readonly BoltFFICallbackHandle handle;");
        sb.AppendLine($"        private readonly {bridgeName}.VTable vtable;");
        sb.AppendLine("        private int active;");
        sb.AppendLine();
        sb.AppendLine($"        internal {proxyName}(BoltFFICallbackHandle handle)");
        sb.AppendLine("        {");
        sb.AppendLine("            this.handle = handle;");
        sb.AppendLine($"            this.vtable = *(({bridgeName}.VTable*)handle.vtable);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        // The sign bit closes the proxy to new calls. The low bits count");
        sb.AppendLine("        // borrowers, including a clone in progress. Never lock across a callback.");
        sb.AppendLine("        private readonly struct __Call : IDisposable");
        sb.AppendLine("        {");
        sb.AppendLine($"            private readonly {proxyName} owner;");
        sb.AppendLine();
        sb.AppendLine($"            internal __Call({proxyName} owner)");
        sb.AppendLine("            {");
        sb.AppendLine("                this.owner = owner;");
        sb.AppendLine("                int count;");
        sb.AppendLine("                do");
        sb.AppendLine("                {");
        sb.AppendLine("                    count = global::System.Threading.Volatile.Read(ref owner.active);");
        sb.AppendLine("                    if (count < 0 || owner.handle.IsNull)");
        sb.AppendLine($"                        throw new global::System.ObjectDisposedException(nameof({proxyName}));");
        sb.AppendLine("                }");
        sb.AppendLine("                while (global::System.Threading.Interlocked.CompareExchange(ref owner.active, checked(count + 1), count) != count);");
        sb.AppendLine("            }");
        sb.AppendLine();
        sb.AppendLine("            public void Dispose()");
        sb.AppendLine("            {");
        sb.AppendLine("                if (global::System.Threading.Interlocked.Decrement(ref owner.active) == int.MinValue)");
        sb.AppendLine("                    owner.vtable.free(owner.handle.handle);");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        internal BoltFFICallbackHandle CloneHandle()");
        sb.AppendLine("        {");
        sb.AppendLine(EnterProxyCall);
        sb.AppendLine("            return new BoltFFICallbackHandle { handle = vtable.clone(handle.handle), vtable = handle.vtable };");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        public void Dispose()");
        sb.AppendLine("        {");
        sb.AppendLine("            if (global::System.Threading.Interlocked.Or(ref active, int.MinValue) == 0 && !handle.IsNull)");
        sb.AppendLine("                vtable.free(handle.handle);");
        sb.AppendLine("            GC.SuppressFinalize(this);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine($"        ~{proxyName}() => Dispose();");
        sb.AppendLine();
        foreach (var method in methods) method.EmitProxy(sb);
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    private sealed partial class CallbackMethod
    {
        internal void EmitProxy(StringBuilder sb)
        {
            var args = new List<string> { "this.handle.handle" };
            foreach (var p in parameters)
            {
                if (p.IsSlice) args.Add($"(nint){p.Local}_ptr, {p.NativeLength}");
                else if (p.Type.Kind == BoltFfiTypeKind.Bool) args.Add($"({p.Name} ? (byte)1 : (byte)0)");
                else args.Add(p.Name);
            }

            sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine($"        public {managedType} {name}({managedParameters})");
            sb.AppendLine("        {");
            sb.AppendLine(EnterProxyCall);
            var slices = parameters.Where(p => p.IsSlice).ToArray();
            var encoded = slices.Where(p => !p.IsVector).ToArray();
            foreach (var p in encoded)
            {
                string writer = p.Local + "_writer";
                sb.AppendLine($"            Span<byte> {writer}_stack = stackalloc byte[256];");
                sb.AppendLine($"            var {writer} = new ValueWireWriter({writer}_stack);");
            }
            string indent = "            ";
            if (encoded.Length > 0)
            {
                sb.AppendLine("            try");
                sb.AppendLine("            {");
                indent += "    ";
            }
            foreach (var p in slices)
            {
                string prepare = p.IsVector ? p.VectorDeclaration
                    : owner.WireWriteStatement(p.Type, p.Name, p.Local + "_writer", isValueWriter: true) + ";";
                sb.AppendLine($"{indent}{prepare}");
            }
            foreach (var p in slices)
                sb.AppendLine($"{indent}fixed ({p.PinnedType}* {p.Local}_ptr = {p.PinnedSpan})");

            string prefix = managedType == "void" ? "" : "return ";
            string suffix = method.ReturnType.Kind == BoltFfiTypeKind.Bool ? " != 0" : "";
            string statement = $"{prefix}this.vtable.{Slot}({string.Join(", ", args)}){suffix};";
            if (slices.Length > 0)
            {
                sb.AppendLine($"{indent}{{");
                sb.AppendLine($"{indent}    {statement}");
                sb.AppendLine($"{indent}}}");
            }
            else sb.AppendLine($"{indent}{statement}");
            if (encoded.Length > 0)
            {
                sb.AppendLine("            }");
                sb.AppendLine("            finally");
                sb.AppendLine("            {");
                foreach (var p in encoded) sb.AppendLine($"                {p.Local}_writer.Dispose();");
                sb.AppendLine("            }");
            }
            sb.AppendLine("        }");
            sb.AppendLine();
        }
    }
}
