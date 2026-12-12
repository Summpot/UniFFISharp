using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    // Both DllImport and the callback table expand a buffered parameter to a
    // pointer/length pair. Names and types must stay in the same order.
    private readonly struct NativeParameter
    {
        internal readonly BoltFfiType Type;
        internal readonly string Name;
        internal readonly string Local;
        internal readonly string? ClassInput;
        internal readonly bool TransfersClass;
        private readonly string? directType;
        private readonly string? vectorElement;

        internal NativeParameter(BoltFfiEmitter emitter, BoltFfiParamDecl parameter, string name)
        {
            Type = parameter.Type;
            Name = name;
            Local = Name.TrimStart('@');
            string? className = Type.Kind == BoltFfiTypeKind.Class ? MapType(Type) : null;
            ClassInput = className != null && emitter.classInputs.ContainsKey(className) ? className : null;
            TransfersClass = ClassInput != null && parameter.TransfersClass;
            directType = emitter.NeedsWireBuffer(Type) ? null : emitter.MapNativeType(Type);
            vectorElement = Type.IsDirectVec ? emitter.DirectElement(Type) : null;
        }

        internal bool IsSlice => directType == null;
        internal string? CallbackBridge => Type.Kind == BoltFfiTypeKind.Callback && !string.IsNullOrEmpty(Type.CustomTypeName)
            ? $"{ToPascal(Type.CustomTypeName)}Bridge" : null;
        internal bool RequiresScope => IsSlice || CallbackBridge != null || ClassInput != null;

        internal string Argument => Type.Kind switch
        {
            BoltFfiTypeKind.Class => $"{Name}.GetHandle()",
            BoltFfiTypeKind.Bool => $"({Name} ? (byte)1 : (byte)0)",
            _ => Name
        };

        // Direct vectors have no wire prefix. Rust counts primitive elements
        // but accepts bytes for records. WireReader always expects bytes.
        internal bool IsVector => vectorElement != null;
        private bool CountsElements => IsVector && Type.InnerType?.Kind != BoltFfiTypeKind.Record;
        private string ElementSize => $"global::System.Runtime.CompilerServices.Unsafe.SizeOf<{vectorElement}>()";
        internal string PinnedType => vectorElement ?? "byte";
        internal string PinnedSpan => IsVector ? $"{Local}_span" : $"{Local}_writer.RawBufferSpan";
        internal string VectorDeclaration =>
            $"var {Local}_span = global::System.Runtime.InteropServices.CollectionsMarshal.AsSpan({Name});";

        internal string NativeLength => !IsVector ? $"(nuint){Local}_writer.Length"
            : CountsElements ? $"(nuint){Local}_span.Length"
            : $"checked((nuint){Local}_span.Length * (nuint){ElementSize})";

        internal string ReaderBytes => CountsElements
            ? $"checked((int){Local}_len * {ElementSize})" : $"checked((int){Local}_len)";

        internal string Types => directType ?? "nint, nuint";
        internal string Declaration(string? value = null) => IsSlice
            ? $"nint {Local}_ptr, nuint {Local}_len"
            : $"{directType} {value ?? Name}";
    }
}
