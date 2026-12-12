using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private const string EnterHandleCall = "using var __call = new __Call(this);";

    private enum ClassUse { Receiver, Borrowed, Transferable }

    // Only wrappers emitted together can share private implementation details.
    // Custom and imported types keep the existing GetHandle contract.
    private static Dictionary<string, ClassUse> FindClassInputs(IReadOnlyList<BoltFfiDecl> declarations,
        IReadOnlyList<BoltFfiDecl> definitions)
    {
        var uses = new Dictionary<string, ClassUse>(StringComparer.Ordinal);
        foreach (var decl in definitions)
            if (decl.Kind == BoltFfiDeclKind.Class && decl.Class != null)
                uses[decl.DeclName] = ClassUse.Receiver;

        if (uses.Count == 0) return uses;
        foreach (var p in NativeCalls(declarations).SelectMany(f => f.Parameters))
        {
            if (p.Type.Kind != BoltFfiTypeKind.Class) continue;
            string name = MapType(p.Type);
            if (uses.TryGetValue(name, out var use) && use != ClassUse.Transferable)
                uses[name] = p.TransfersClass ? ClassUse.Transferable : ClassUse.Borrowed;
        }
        return uses;
    }

    private static void EmitClassHandle(StringBuilder sb, string className, ClassUse usage)
    {
        sb.AppendLine("        private nint handle;");
        sb.AppendLine();
        sb.AppendLine("        [MethodImpl(MethodImplOptions.AggressiveInlining)]");
        sb.AppendLine("        internal nint GetHandle()");
        sb.AppendLine("        {");
        sb.AppendLine("            nint h = handle;");
        if (usage == ClassUse.Transferable)
        {
            sb.AppendLine("            int state = global::System.Threading.Volatile.Read(ref __active);");
            sb.AppendLine("            if (h == 0 || state < 0) ThrowDisposed();");
            sb.AppendLine("            if (state == __Transferring) __ThrowInUse();");
        }
        else sb.AppendLine("            if (h == 0 || global::System.Threading.Volatile.Read(ref __active) < 0) ThrowDisposed();");
        sb.AppendLine("            return h;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        [MethodImpl(MethodImplOptions.NoInlining)]");
        sb.AppendLine($"        private static void ThrowDisposed() => throw new global::System.ObjectDisposedException(nameof({className}));");
        sb.AppendLine();
    }

    // Both a native class receiver and a callback proxy must outlive a
    // reentrant Dispose. Each owner supplies its own handle ABI and release.
    private static void EmitHandleLifetime(StringBuilder sb, string typeName, string emptyHandle, string release,
        ClassUse usage = ClassUse.Receiver)
    {
        sb.AppendLine("        private int __active;");
        sb.AppendLine();
        sb.AppendLine("        // The sign bit closes the handle to new calls. The low bits count");
        sb.AppendLine("        // active calls. The final borrower releases a closed handle.");
        string access = usage == ClassUse.Receiver ? "private" : "internal";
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
        if (usage == ClassUse.Transferable)
            sb.AppendLine("                    if (count == __Transferring) __ThrowInUse();");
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
        if (usage == ClassUse.Transferable) EmitClassTransfer(sb);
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

    // A ByValue parameter is consumed at the native call, even for a Result
    // error. Reserve it exclusively while evaluating later arguments. The
    // sign bit may still be set by Dispose while the transfer is in flight.
    private static void EmitClassTransfer(StringBuilder sb)
    {
        sb.AppendLine("        private const int __Transferring = int.MaxValue;");
        sb.AppendLine("        private static void __ThrowInUse() => throw new global::System.InvalidOperationException(\"Cannot transfer a class handle while it is in use.\");");
        sb.AppendLine();
        sb.AppendLine("        internal nint __BeginTransfer()");
        sb.AppendLine("        {");
        sb.AppendLine("            nint value = GetHandle();");
        sb.AppendLine("            int previous = global::System.Threading.Interlocked.CompareExchange(ref __active, __Transferring, 0);");
        sb.AppendLine("            if (previous < 0) ThrowDisposed();");
        sb.AppendLine("            if (previous != 0) __ThrowInUse();");
        sb.AppendLine("            return value;");
        sb.AppendLine("        }");
        sb.AppendLine();
        sb.AppendLine("        internal void __EndTransfer(bool consumed)");
        sb.AppendLine("        {");
        sb.AppendLine("            if (consumed)");
        sb.AppendLine("            {");
        sb.AppendLine("                handle = 0;");
        sb.AppendLine("                global::System.Threading.Interlocked.Exchange(ref __active, int.MinValue);");
        sb.AppendLine("                GC.SuppressFinalize(this);");
        sb.AppendLine("            }");
        sb.AppendLine("            else if (global::System.Threading.Interlocked.Add(ref __active, -__Transferring) == int.MinValue)");
        sb.AppendLine("            {");
        sb.AppendLine("                __ReleaseHandle();");
        sb.AppendLine("            }");
        sb.AppendLine("        }");
        sb.AppendLine();
    }
}
