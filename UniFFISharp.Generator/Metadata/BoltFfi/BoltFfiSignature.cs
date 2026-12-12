using System.Linq;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

// Both coexistence and missing-export predictions inspect the same decoded
// type tree. Only a real export also needs a symbol and an explicit result.
internal static class BoltFfiSignature
{
    internal static bool HasSupportedTypes(BoltFfiFunctionDecl function) =>
        function.Parameters.All(p => IsSupported(p.Type)) &&
        (function.ReturnType == null || IsSupported(function.ReturnType, allowVoid: true));

    private static bool IsSupported(BoltFfiType? type, bool allowVoid = false)
    {
        if (type == null) return false;
        if (type.Kind == BoltFfiTypeKind.Void) return allowVoid;

        return type.Kind switch
        {
            BoltFfiTypeKind.Bool or BoltFfiTypeKind.Int8 or BoltFfiTypeKind.UInt8 or
            BoltFfiTypeKind.Int16 or BoltFfiTypeKind.UInt16 or BoltFfiTypeKind.Int32 or
            BoltFfiTypeKind.UInt32 or BoltFfiTypeKind.Int64 or BoltFfiTypeKind.UInt64 or
            BoltFfiTypeKind.Float32 or BoltFfiTypeKind.Float64 or
            BoltFfiTypeKind.String or BoltFfiTypeKind.Bytes or
            BoltFfiTypeKind.Duration or BoltFfiTypeKind.DateTime or
            BoltFfiTypeKind.Guid or BoltFfiTypeKind.Uri or
            BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum or
            BoltFfiTypeKind.Class or BoltFfiTypeKind.Callback => true,

            BoltFfiTypeKind.Option or BoltFfiTypeKind.Sequence or BoltFfiTypeKind.Set =>
                type.InnerType != null && IsSupported(type.InnerType),

            BoltFfiTypeKind.Map =>
                type.KeyType != null && type.ValueType != null &&
                IsSupported(type.KeyType) && IsSupported(type.ValueType),

            _ => false
        };
    }
}
