using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private static void EmitCallbackProxy(StringBuilder sb, string ifaceName, string proxyName,
        string bridgeName, CallbackMethod[] methods)
    {
        sb.AppendLine($"    public sealed unsafe class {proxyName} : {ifaceName}, IDisposable");
        sb.AppendLine("    {");
        sb.AppendLine("        private readonly BoltFFICallbackHandle handle;");
        sb.AppendLine($"        private readonly {bridgeName}.VTable vtable;");
        sb.AppendLine();
        sb.AppendLine($"        internal {proxyName}(BoltFFICallbackHandle handle)");
        sb.AppendLine("        {");
        sb.AppendLine("            this.handle = handle;");
        sb.AppendLine($"            this.vtable = *(({bridgeName}.VTable*)handle.vtable);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        internal BoltFFICallbackHandle CloneHandle()");
        sb.AppendLine("        {");
        sb.AppendLine($"            {EnterHandleCall}");
        sb.AppendLine("            return new BoltFFICallbackHandle { handle = vtable.clone(handle.handle), vtable = handle.vtable };");
        sb.AppendLine("        }");
        sb.AppendLine();
        EmitHandleLifetime(sb, proxyName, "handle.IsNull", "vtable.free(handle.handle);");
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
            sb.AppendLine($"            {EnterHandleCall}");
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
