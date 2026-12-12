using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator;

// Only numeric scalars pass directly through both the wire and native call.
// Booleans are scalar for arbitration and streams, but need an FFI conversion.
internal readonly struct NumericBinding(string keyword, string futureSuffix, int width)
{
    internal string Keyword => keyword;
    internal string FutureSuffix => futureSuffix;
    internal int Width => width;

    internal static NumericBinding? For(TypeKind kind) => kind switch
    {
        TypeKind.UInt8 => new("byte", "u8", 1),
        TypeKind.Int8 => new("sbyte", "i8", 1),
        TypeKind.UInt16 => new("ushort", "u16", 2),
        TypeKind.Int16 => new("short", "i16", 2),
        TypeKind.UInt32 => new("uint", "u32", 4),
        TypeKind.Int32 => new("int", "i32", 4),
        TypeKind.UInt64 => new("ulong", "u64", 8),
        TypeKind.Int64 => new("long", "i64", 8),
        TypeKind.Float32 => new("float", "f32", 4),
        TypeKind.Float64 => new("double", "f64", 8),
        _ => null
    };

    internal static bool IsScalar(TypeKind kind) => kind == TypeKind.Boolean || For(kind).HasValue;
}
