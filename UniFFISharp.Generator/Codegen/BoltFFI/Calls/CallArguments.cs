using System.Collections.Generic;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private sealed partial class CallBody
    {
        // Pins and rented buffers belong to the initial native call, never to future polling.
        private void EmitCallWithArguments(string indent)
        {
            // Declare cleanup targets before the try. Rent and encode inside it so a
            // failure in any parameter also releases every earlier argument.
            var declarations = new List<string>();
            var setup = new List<string>();
            var cleanup = new List<string>();
            List<(string Rollback, string? Commit)>? transfers = null;
            var pins = new List<(string ptrType, string ptrName, string targetExpr)>();
            var arguments = new List<string>();
            if (kind == CallKind.Method) arguments.Add("GetHandle()");
            if (IsAsync) declarations.Add($"{result.InitialReturnType} {FutureHandle} = 0;");

            void Pin(string type, string local, string span, string length)
            {
                pins.Add((type, $"{local}_ptr", span));
                arguments.Add($"{local}_ptr_nint");
                arguments.Add(length);
            }

            foreach (var p in signature.NativeParameters(owner))
            {
                string local = p.Local;
                string value = p.Name;
                if (p.Type.Kind is BoltFfiTypeKind.String or BoltFfiTypeKind.Bytes)
                {
                    declarations.Add($"byte[]? {local}_rented = null;");
                    string span = IsAsync ? $"{local}_wire" : $"{local}_span";
                    bool text = p.Type.Kind == BoltFfiTypeKind.String;
                    if (text)
                    {
                        setup.Add($"int {local}_len = {value}?.Length ?? 0;");
                        setup.Add($"int {local}_maxBytes = {local}_len <= 680 ? 4 + {local}_len * 3 : 0;");
                        setup.Add($"Span<byte> {span} = {local}_maxBytes > 0 ? stackalloc byte[{local}_maxBytes] : ({local}_rented = global::System.Buffers.ArrayPool<byte>.Shared.Rent(checked(4 + {local}_len * 3))).AsSpan(0, checked(4 + {local}_len * 3));");
                        setup.Add($"int {local}_utf8Len = {local}_len == 0 ? 0 : global::System.Text.Encoding.UTF8.GetBytes({value}.AsSpan(), {span}.Slice(4));");
                        setup.Add($"global::System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian({span}, (uint){local}_utf8Len);");
                    }
                    else
                    {
                        setup.Add($"int {local}_len = {value} != null ? {value}.Length : 0;");
                        setup.Add($"Span<byte> {span} = {local}_len <= 2044 ? stackalloc byte[4 + {local}_len] : ({local}_rented = global::System.Buffers.ArrayPool<byte>.Shared.Rent(4 + {local}_len)).AsSpan(0, 4 + {local}_len);");
                        setup.Add($"global::System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian({span}, (uint){local}_len);");
                        setup.Add($"if ({value} != null && {local}_len > 0) {value}.AsSpan().CopyTo({span}.Slice(4));");
                    }
                    cleanup.Add($"if ({local}_rented != null) global::System.Buffers.ArrayPool<byte>.Shared.Return({local}_rented);");
                    string length = text ? $"{local}_utf8Len" : $"{local}_len";
                    Pin("byte", local, span, $"(nuint)(4 + {length})");
                }
                else if (p.IsSlice)
                {
                    if (p.IsVector) setup.Add(p.VectorDeclaration);
                    else
                    {
                        declarations.Add($"Span<byte> {local}_stack = stackalloc byte[256];");
                        declarations.Add($"var {local}_writer = new ValueWireWriter({local}_stack);");
                        setup.Add($"{owner.WireWriteStatement(p.Type, value, $"{local}_writer", isValueWriter: true)};");
                        cleanup.Add($"{local}_writer.Dispose();");
                    }
                    Pin(p.PinnedType, local, p.PinnedSpan, p.NativeLength);
                }
                else if (p.CallbackBridge is { } bridge)
                {
                    // Keep C# argument evaluation order, including disposed class handles.
                    string handle = $"__callback_{local}";
                    declarations.Add($"BoltFFICallbackHandle {handle} = default;");
                    arguments.Add($"{handle} = {bridge}.Create({value})");
                    // Proxies can wrap a foreign vtable. Its free slot owns the clone.
                    string rollback = $"if (!{handle}.IsNull) (({bridge}.VTable*){handle}.vtable)->free({handle}.handle);";
                    (transfers ??= new()).Add((rollback, null));
                }
                else if (p.TransfersClass)
                {
                    string handle = $"__transfer_{local}";
                    declarations.Add($"nint {handle} = 0;");
                    arguments.Add($"{handle} = {value}.__BeginTransfer()");
                    (transfers ??= new()).Add(($"if ({handle} != 0) {value}.__EndTransfer(false);",
                        $"{value}.__EndTransfer(true);"));
                }
                else
                {
                    if (p.ClassInput != null)
                        setup.Add($"using var __call_{local} = new {p.ClassInput}.__Call({value});");
                    arguments.Add(p.Argument);
                }
            }

            if (!IsAsync && result.HasOutValue)
            {
                string variable = OutputName;
                if (result.ValueType != retType || transfers != null)
                {
                    setup.Add($"{result.ValueType} {variable} = default;");
                    arguments.Add($"out {variable}");
                }
                else arguments.Add($"out {retType} {variable}");
            }

            void Open(string statement)
            {
                sb.AppendLine($"{indent}{statement}");
                sb.AppendLine($"{indent}{{");
                indent += "    ";
            }

            void Close()
            {
                indent = indent.Substring(0, indent.Length - 4);
                sb.AppendLine($"{indent}}}");
            }

            foreach (string line in declarations) sb.AppendLine($"{indent}{line}");
            if (cleanup.Count != 0) Open("try");
            foreach (string line in setup) sb.AppendLine($"{indent}{line}");
            if (kind == CallKind.Method) sb.AppendLine($"{indent}{EnterHandleCall}");
            if (pins.Count != 0) Open("unsafe");
            foreach (var (type, name, span) in pins)
            {
                Open($"fixed ({type}* {name} = {span})");
                sb.AppendLine($"{indent}nint {name}_nint = (nint){name};");
            }

            string call = $"NativeMethods.{func.Symbol}({string.Join(", ", arguments)})";
            if (transfers == null) Invoke(indent, call);
            else
            {
                // The native call takes ownership even when lifting its return
                // value or reporting a Rust error will throw. Guard just the invocation.
                bool returns = result.InitialReturnType != "void";
                if (returns) sb.AppendLine($"{indent}{result.InitialReturnType} __nativeResult;");
                Open("try");
                string assignment = returns ? "__nativeResult = " : "";
                sb.AppendLine($"{indent}{assignment}{call};");
                Close();
                Open("catch");
                Open("unsafe");
                for (int i = transfers.Count - 1; i >= 0; i--)
                    sb.AppendLine($"{indent}{transfers[i].Rollback}");
                Close();
                sb.AppendLine($"{indent}throw;");
                Close();
                foreach (var transfer in transfers)
                    if (transfer.Commit != null) sb.AppendLine($"{indent}{transfer.Commit}");
                if (returns) Invoke(indent, "__nativeResult");
            }

            if (pins.Count != 0)
            {
                for (int i = 0; i < pins.Count; i++) Close();
                Close(); // unsafe
            }
            if (cleanup.Count != 0)
            {
                Close();
                Open("finally");
                foreach (string line in cleanup) sb.AppendLine($"{indent}{line}");
                Close();
            }
        }
    }
}
