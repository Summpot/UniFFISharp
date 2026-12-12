using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator;

// Selection and generation must agree on the built-in types and their ABI.
// A boolean is scalar but uses a byte at the boundary and is not bulk-copied.
internal readonly struct BoltFfiBuiltin
{
    private enum Storage { Number, Boolean, BufferedValue, BufferedReference }

    private readonly Storage storage;
    internal string ManagedType { get; }
    internal string Codec { get; }
    internal bool IsNumeric => storage == Storage.Number;
    internal bool IsScalar => storage is Storage.Number or Storage.Boolean;
    internal bool IsValueType => storage != Storage.BufferedReference;

    private BoltFfiBuiltin(string managedType, string codec, Storage storage = Storage.Number)
    {
        ManagedType = managedType;
        Codec = codec;
        this.storage = storage;
    }

    internal static BoltFfiBuiltin? For(BoltFfiTypeKind kind) => kind switch
    {
        BoltFfiTypeKind.Bool => new("bool", "Bool", Storage.Boolean),
        BoltFfiTypeKind.Int8 => new("sbyte", "I8"),
        BoltFfiTypeKind.UInt8 => new("byte", "U8"),
        BoltFfiTypeKind.Int16 => new("short", "I16"),
        BoltFfiTypeKind.UInt16 => new("ushort", "U16"),
        BoltFfiTypeKind.Int32 => new("int", "I32"),
        BoltFfiTypeKind.UInt32 => new("uint", "U32"),
        BoltFfiTypeKind.Int64 => new("long", "I64"),
        BoltFfiTypeKind.UInt64 => new("ulong", "U64"),
        BoltFfiTypeKind.Float32 => new("float", "F32"),
        BoltFfiTypeKind.Float64 => new("double", "F64"),
        BoltFfiTypeKind.String => new("string", "String", Storage.BufferedReference),
        BoltFfiTypeKind.Bytes => new("byte[]", "Bytes", Storage.BufferedReference),
        BoltFfiTypeKind.Duration => new("global::System.TimeSpan", "Duration", Storage.BufferedValue),
        BoltFfiTypeKind.DateTime => new("global::System.DateTimeOffset", "DateTime", Storage.BufferedValue),
        BoltFfiTypeKind.Guid => new("global::System.Guid", "Guid", Storage.BufferedValue),
        BoltFfiTypeKind.Uri => new("global::System.Uri", "Uri", Storage.BufferedReference),
        _ => null
    };
}
