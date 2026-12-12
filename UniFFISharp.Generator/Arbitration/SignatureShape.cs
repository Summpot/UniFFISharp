using System;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Arbitration;

/// <summary>Top-level facts used by the ordered engine heuristics.</summary>
internal struct SignatureShape
{
    internal bool IsFallible { get; }
    internal bool IsPureScalar { get; }
    internal bool IsSingleStringReturn { get; }
    internal bool HasStringInput { get; }
    internal bool HasRecord { get; private set; }
    internal bool HasObject { get; private set; }
    internal bool HasBytes { get; private set; }
    internal bool HasCollectionOrDataEnum { get; private set; }

    internal SignatureShape(FnMetadata? uni, BoltFfiFunctionDecl? bolt) : this()
    {
        IsFallible = uni?.Throws != null || bolt?.HasError == true;

        // Both exports contribute top-level types. UniFFI, when present, owns
        // the scalar and string input counts. BoltFFI knows which enums are flat.
        bool scalar = uni != null || bolt != null;
        bool nonStringsScalar = true;
        int strings = 0;
        bool hasFlatEnums = false;
        if (bolt != null)
        {
            foreach (var p in bolt.Parameters)
            {
                Include(p.Type);
                hasFlatEnums |= IsFlatEnum(p.Type);
                bool isString = p.Type.Kind == BoltFfiTypeKind.String;
                HasStringInput |= isString;
                if (uni != null) continue;

                bool isScalar = IsScalar(p.Type);
                scalar &= isScalar;
                if (isString) strings++;
                else nonStringsScalar &= isScalar;
            }

            if (bolt.ReturnType is { } result)
            {
                Include(result);
                if (uni == null) scalar &= result.Kind == BoltFfiTypeKind.Void || IsScalar(result);
            }
        }

        if (uni != null)
        {
            foreach (var p in uni.Inputs)
            {
                bool isScalar = NumericBinding.IsScalar(p.Type.Kind) ||
                    (bolt != null && hasFlatEnums && MatchesFlatEnum(bolt, p.Name));
                Include(p.Type.Kind, isScalar);
                scalar &= isScalar;
                if (p.Type.Kind == TypeKind.String) strings++;
                else nonStringsScalar &= isScalar;
            }

            if (uni.ReturnType is { } result)
            {
                bool isScalar = NumericBinding.IsScalar(result.Kind) || IsFlatEnum(bolt?.ReturnType);
                Include(result.Kind, isScalar);
                scalar &= isScalar;
            }
        }

        IsPureScalar = scalar;
        HasStringInput |= strings != 0;
        bool returnsString = uni?.ReturnType is { } ret
            ? ret is { Kind: TypeKind.String } or { Kind: TypeKind.Option, InnerType.Kind: TypeKind.String }
            : bolt?.ReturnType is { Kind: BoltFfiTypeKind.String } or
                { Kind: BoltFfiTypeKind.Option, InnerType.Kind: BoltFfiTypeKind.String };
        IsSingleStringReturn = returnsString && strings <= 1 && nonStringsScalar;
    }

    private void Include(TypeKind kind, bool scalar)
    {
        HasRecord |= kind == TypeKind.Record;
        HasObject |= kind == TypeKind.Interface;
        HasBytes |= kind == TypeKind.Bytes;
        HasCollectionOrDataEnum |= kind is TypeKind.Sequence or TypeKind.Map or TypeKind.Set ||
            (kind == TypeKind.Enum && !scalar);
    }

    private void Include(BoltFfiType type)
    {
        HasRecord |= type.Kind == BoltFfiTypeKind.Record;
        HasObject |= type.Kind == BoltFfiTypeKind.Class;
        HasBytes |= type.Kind == BoltFfiTypeKind.Bytes;
        HasCollectionOrDataEnum |= type.Kind is BoltFfiTypeKind.Sequence or BoltFfiTypeKind.Map or BoltFfiTypeKind.Set ||
            (type.Kind == BoltFfiTypeKind.Enum && !type.IsCStyleEnum);
    }

    private static bool IsScalar(BoltFfiType type) =>
        BoltFfiBuiltin.For(type.Kind) is { IsScalar: true } || IsFlatEnum(type);

    private static bool IsFlatEnum(BoltFfiType? type) => type is { Kind: BoltFfiTypeKind.Enum, IsCStyleEnum: true };

    private static bool MatchesFlatEnum(BoltFfiFunctionDecl bolt, string name)
    {
        // Test all aliases for each parameter in declaration order. An earlier
        // non-enum match takes precedence over a later exact name.
        const StringComparison ignoreCase = StringComparison.OrdinalIgnoreCase;
        string? compact = null, pascal = null;
        foreach (var p in bolt.Parameters)
        {
            if (string.Equals(p.Name, name, ignoreCase) ||
                string.Equals(p.Name.Replace("_", ""), compact ??= name.Replace("_", ""), ignoreCase) ||
                string.Equals(BindingNames.ToPascalCase(p.Name), pascal ??= BindingNames.ToPascalCase(name), ignoreCase))
                return IsFlatEnum(p.Type);
        }
        return false;
    }
}
