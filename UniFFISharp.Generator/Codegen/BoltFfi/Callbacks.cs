using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private void EmitCallback(StringBuilder sb, BoltFfiCallbackDecl callback, CallbackDispatch callbacks)
    {
        string cbName = callback.Name.ToPascalCase();
        if (string.IsNullOrEmpty(cbName)) return;
        string cleanCb = cbName.TrimStart('@');
        string ifaceName = BindingNames.CallbackInterface(cbName);
        string proxyName = $"{cleanCb}Proxy";
        string bridgeName = $"{cleanCb}Bridge";

        var methods = callback.Methods.Select(m => new CallbackMethod(this, m)).ToArray();

        // Interface definition
        AppendDocComment(sb, callback.DocComment, "    ");
        sb.AppendLine($"    public partial interface {ifaceName}");
        sb.AppendLine("    {");
        foreach (var method in methods) method.EmitDeclaration(sb);
        sb.AppendLine("    }");
        sb.AppendLine();

        // Proxy class wrapping BoltFFICallbackHandle
        sb.AppendLine($"    public sealed unsafe class {proxyName} : {ifaceName}, IDisposable");
        sb.AppendLine("    {");
        sb.AppendLine("        private BoltFFICallbackHandle handle;");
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
        sb.AppendLine($"            if (handle.IsNull) throw new global::System.ObjectDisposedException(nameof({proxyName}));");
        sb.AppendLine("            return new BoltFFICallbackHandle { handle = vtable.clone(handle.handle), vtable = handle.vtable };");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        public void Dispose()");
        sb.AppendLine("        {");
        sb.AppendLine("            if (!handle.IsNull)");
        sb.AppendLine("            {");
        sb.AppendLine("                ulong h = handle.handle;");
        sb.AppendLine("                handle = BoltFFICallbackHandle.Null;");
        sb.AppendLine("                vtable.free(h);");
        sb.AppendLine("            }");
        sb.AppendLine("            GC.SuppressFinalize(this);");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine($"        ~{proxyName}() => Dispose();");
        sb.AppendLine();

        foreach (var method in methods) method.EmitProxy(sb, proxyName);
        sb.AppendLine("    }");
        sb.AppendLine();

        // Bridge class with VTable and thread-safe handle map
        sb.AppendLine($"    internal static unsafe partial class {bridgeName}");
        sb.AppendLine("    {");
        sb.AppendLine($"        private static readonly ConcurrentHandleMap<{ifaceName}> Handles = new();");
        sb.AppendLine("        private static readonly nint VTablePointer;");
        sb.AppendLine();

        // VTable struct
        sb.AppendLine("        [StructLayout(LayoutKind.Sequential)]");
        sb.AppendLine("        internal struct VTable");
        sb.AppendLine("        {");
        sb.AppendLine("            internal delegate* unmanaged[Cdecl]<ulong, void> free;");
        sb.AppendLine("            internal delegate* unmanaged[Cdecl]<ulong, ulong> clone;");
        foreach (var method in methods) method.EmitSlot(sb);
        sb.AppendLine("        }");
        sb.AppendLine();

        // Static constructor
        sb.AppendLine($"        static {bridgeName}()");
        sb.AppendLine("        {");
        sb.AppendLine("            var table = new VTable");
        sb.AppendLine("            {");
        sb.AppendLine("                free = &Free,");
        sb.AppendLine("                clone = &Clone,");
        foreach (var method in methods)
            sb.AppendLine($"                {method.Slot} = &{method.Implementation},");
        sb.AppendLine("            };");
        sb.AppendLine("            VTablePointer = Marshal.AllocHGlobal(sizeof(VTable));");
        sb.AppendLine("            *(VTable*)VTablePointer = table;");
        if (!string.IsNullOrEmpty(callback.RegisterSymbol))
        {
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            sb.AppendLine($"                NativeMethods.{callback.RegisterSymbol}(VTablePointer);");
            sb.AppendLine("            }");
            sb.AppendLine("            catch");
            sb.AppendLine("            {");
            sb.AppendLine("                Marshal.FreeHGlobal(VTablePointer);");
            sb.AppendLine("                throw;");
            sb.AppendLine("            }");
        }
        sb.AppendLine("        }");
        sb.AppendLine();

        // Create & Wrap
        sb.AppendLine($"        internal static BoltFFICallbackHandle Create({ifaceName}? callback)");
        sb.AppendLine("        {");
        sb.AppendLine("            _ = VTablePointer;");
        sb.AppendLine("            if (callback == null) return BoltFFICallbackHandle.Null;");
        sb.AppendLine($"            if (callback is {proxyName} proxy) return proxy.CloneHandle();");
        sb.AppendLine("            ulong id = Handles.Insert(callback);");
        if (!string.IsNullOrEmpty(callback.CreateHandleSymbol))
        {
            // A missing entry point or an unregistered table leaves ownership here.
            sb.AppendLine("            BoltFFICallbackHandle created = default;");
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            sb.AppendLine($"                created = NativeMethods.{callback.CreateHandleSymbol}(id);");
            sb.AppendLine("                return created;");
            sb.AppendLine("            }");
            sb.AppendLine("            finally");
            sb.AppendLine("            {");
            sb.AppendLine("                if (created.IsNull) Handles.Remove(id);");
            sb.AppendLine("            }");
        }
        else
        {
            sb.AppendLine("            return new BoltFFICallbackHandle { handle = id, vtable = VTablePointer };");
        }
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine($"        internal static {ifaceName} Wrap(BoltFFICallbackHandle handle) => new {proxyName}(handle);");
        sb.AppendLine();

        // Free & Clone & Method Implementations
        sb.AppendLine("        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
        sb.AppendLine("        private static void Free(ulong handle) => Handles.Remove(handle);");
        sb.AppendLine();
        sb.AppendLine("        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
        sb.AppendLine("        private static ulong Clone(ulong handle) => Handles.TryGet(handle, out var callback) ? Handles.Insert(callback) : 0;");
        sb.AppendLine();
        var matchedImplementations = callbacks.Implementations(ifaceName);

        foreach (var method in methods) method.EmitBridge(sb, ifaceName, matchedImplementations);
        sb.AppendLine("    }");
        sb.AppendLine();
    }

    // One method describes both directions of the same Cdecl slot. Defaults are
    // exposed on the interface only. The proxy and hook use the concrete signature.
    private sealed class CallbackMethod
    {
        private readonly BoltFfiEmitter owner;
        private readonly BoltFfiFunctionDecl method;
        private readonly MethodSignature signature;
        private readonly NativeParameter[] parameters;
        private readonly NativeParameter[] slices;
        private readonly string name;
        private readonly string managedType;
        private readonly string nativeType;
        private readonly string managedParameters;
        private readonly string hook;
        internal string Slot { get; }
        internal string Implementation { get; }

        internal CallbackMethod(BoltFfiEmitter owner, BoltFfiFunctionDecl method)
        {
            this.owner = owner;
            this.method = method;
            signature = new MethodSignature(method);
            parameters = signature.NativeParameters(owner).ToArray();
            slices = parameters.Where(p => p.IsSlice).ToArray();
            name = ToPascal(method.Name);
            managedType = MapType(method.ReturnType);
            nativeType = owner.MapNativeType(method.ReturnType);
            managedParameters = signature.Parameters(includeDefaults: false);
            hook = "TryDevirtualize" + name.TrimStart('@');
            Slot = ToCamel(name).TrimStart('@');
            Implementation = name.TrimStart('@') + "Impl";
        }

        internal void EmitDeclaration(StringBuilder sb)
        {
            signature.AppendDocumentation(sb, hasCancellation: false);
            sb.AppendLine($"        {managedType} {name}({signature.Parameters()});");
        }

        internal void EmitSlot(StringBuilder sb)
        {
            var types = new List<string> { "ulong" };
            foreach (var p in parameters) types.Add(p.Types);
            types.Add(nativeType);
            sb.AppendLine($"            internal delegate* unmanaged[Cdecl]<{string.Join(", ", types)}> {Slot};");
        }

        internal void EmitProxy(StringBuilder sb, string proxyName)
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
            sb.AppendLine($"            if (this.handle.IsNull) throw new global::System.ObjectDisposedException(nameof({proxyName}));");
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

        internal void EmitBridge(StringBuilder sb, string ifaceName, CallbackDispatch.Target[] implementations)
        {
            var native = new List<string> { "ulong handle" };
            var args = new List<string>();
            for (int i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                string value = CallbackDispatch.Argument(i);
                native.Add(p.Declaration(value));
                args.Add(p.Type.Kind == BoltFfiTypeKind.Bool ? $"({value} != 0)" : value);
            }

            bool returns = method.ReturnType.Kind != BoltFfiTypeKind.Void;
            string hookParams = CallbackDispatch.HookParameters(ifaceName, managedParameters, returns ? managedType : null, signature.Names);
            sb.AppendLine($"        static partial void {hook}({hookParams});");
            sb.AppendLine();
            sb.AppendLine("        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
            sb.AppendLine("        [global::System.Runtime.CompilerServices.SkipLocalsInit]");
            sb.AppendLine($"        private static {nativeType} {Implementation}({string.Join(", ", native)})");
            sb.AppendLine("        {");
            sb.AppendLine("            try");
            sb.AppendLine("            {");
            sb.AppendLine("                if (Handles.TryGet(handle, out var cb))");
            sb.AppendLine("                {");
            for (int i = 0; i < parameters.Length; i++)
            {
                var p = parameters[i];
                if (!p.IsSlice) continue;
                sb.AppendLine($"                    var {p.Local}_reader = new WireReader((byte*){p.Local}_ptr, {p.ReaderBytes});");
                sb.AppendLine($"                    var {CallbackDispatch.Argument(i)} = {owner.WireReadExpr(p.Type, p.Local + "_reader")};");
            }
            EmitDispatch(sb, implementations, args, returns);
            sb.AppendLine("                }");
            if (returns) sb.AppendLine("                return default!;");
            sb.AppendLine("            }");
            sb.AppendLine("            catch (global::System.Exception)");
            sb.AppendLine("            {");
            sb.AppendLine(returns
                ? "                return default!;"
                : "                // Catch all exceptions to prevent unwinding across unmanaged boundary");
            sb.AppendLine("            }");
            sb.AppendLine("        }");
            sb.AppendLine();
        }

        private void EmitDispatch(StringBuilder sb, CallbackDispatch.Target[] implementations, List<string> args, bool returns)
        {
            string AsNative(string value) => method.ReturnType.Kind == BoltFfiTypeKind.Bool
                ? $"(byte)({value} ? 1 : 0)" : value;
            string arguments = string.Join(", ", args);
            string Call(string receiver)
            {
                string expression = $"{receiver}.{name}({arguments})";
                return returns ? $"return {AsNative(expression)};" : $"{expression};";
            }

            var hookArgs = new List<string> { "cb" };
            hookArgs.AddRange(args);
            if (returns) hookArgs.Add("ref result");
            hookArgs.Add("ref handled");
            sb.AppendLine("                    bool handled = false;");
            if (returns) sb.AppendLine($"                    {managedType} result = default!;");
            sb.AppendLine($"                    {hook}({string.Join(", ", hookArgs)});");
            sb.AppendLine(returns
                ? $"                    if (handled) return {AsNative("result")};"
                : "                    if (handled) return;");

            foreach (var target in implementations)
            {
                sb.AppendLine($"                    if ({target.Condition("cb")})");
                sb.AppendLine("                    {");
                sb.AppendLine($"                        {Call(target.Local)}");
                if (!returns) sb.AppendLine("                        return;");
                sb.AppendLine("                    }");
            }
            sb.AppendLine($"                    {Call("cb")}");
        }
    }
}
