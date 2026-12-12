using System;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private bool NeedsWireBuffer(BoltFfiType ty)
    {
        if (BoltFfiBuiltin.For(ty.Kind) is { } builtin) return !builtin.IsScalar;
        return ty.Kind switch
        {
            BoltFfiTypeKind.Sequence or BoltFfiTypeKind.Map or BoltFfiTypeKind.Set => true,
            BoltFfiTypeKind.Record => !ty.IsDirectRecord,
            BoltFfiTypeKind.Enum => !IsNativeEnum(ty),
            BoltFfiTypeKind.Option => true,
            _ => false
        };
    }

    // The runtime has specialized option codecs for every built-in except Uri.
    private static string? WireCodec(BoltFfiType type)
    {
        if (type.Kind != BoltFfiTypeKind.Option) return BoltFfiBuiltin.For(type.Kind)?.Codec;
        if (type.InnerType is { Kind: not BoltFfiTypeKind.Uri } inner && BoltFfiBuiltin.For(inner.Kind) is { } builtin)
            return "Option" + builtin.Codec;
        return null;
    }

    private string DirectElement(BoltFfiType vector) =>
        vector.InnerType is { Kind: BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum } named
            ? QualifyType(named) : MapType(vector.InnerType ?? BoltFfiType.Void);

    private static BoltFfiType MapKey(BoltFfiType map) =>
        map.KeyType ?? BoltFfiType.Primitive(BoltFfiTypeKind.String);

    private string WireReadExpr(BoltFfiType ty, string readerVar = "reader")
    {
        if (WireCodec(ty) is { } codec) return $"{readerVar}.Read{codec}()";

        string Read(BoltFfiType? type, string name) =>
            $"static (ref WireReader {name}) => {WireReadExpr(type ?? BoltFfiType.Void, name)}";

        string elemVar = readerVar == "reader" ? "r" : (readerVar.StartsWith("r") ? readerVar + "_" : "r");
        string keyVar = readerVar == "reader" ? "rk" : readerVar + "k";
        string valVar = readerVar == "reader" ? "rv" : readerVar + "v";

        return ty.Kind switch
        {
            BoltFfiTypeKind.Enum when IsIntegerTag(ty) => $"({QualifyType(ty)}){readerVar}.ReadI32()",
            BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum => $"{QualifyType(ty)}.Decode(ref {readerVar})",
            BoltFfiTypeKind.Sequence when ty.IsDirectVec => $"{readerVar}.ReadDirectList<{DirectElement(ty)}>()",
            BoltFfiTypeKind.Sequence when IsBlittablePrimitive(ty.InnerType) => $"{readerVar}.ReadUnmanagedList<{MapType(ty.InnerType!)}>()",
            BoltFfiTypeKind.Sequence when ty.InnerType?.Kind == BoltFfiTypeKind.String => $"{readerVar}.ReadStringList()",
            BoltFfiTypeKind.Sequence when ty.InnerType?.Kind == BoltFfiTypeKind.Record => $"{QualifyType(ty.InnerType)}.DecodeList(ref {readerVar})",
            BoltFfiTypeKind.Sequence when ty.InnerType?.Kind == BoltFfiTypeKind.Enum && !IsIntegerTag(ty.InnerType) => $"{QualifyType(ty.InnerType)}.DecodeList(ref {readerVar})",
            BoltFfiTypeKind.Sequence => $"{readerVar}.ReadList({Read(ty.InnerType, elemVar)})",
            BoltFfiTypeKind.Map => $"{readerVar}.ReadMap({Read(MapKey(ty), keyVar)}, {Read(ty.ValueType, valVar)})",
            BoltFfiTypeKind.Set => $"{readerVar}.ReadSet({Read(ty.InnerType, elemVar)})",
            BoltFfiTypeKind.Option => $"{readerVar}.Read{OptionCodec(ty.InnerType)}({Read(ty.InnerType, elemVar)})",
            _ => $"{readerVar}.ReadI32()"
        };
    }

    private static bool IsBlittablePrimitive(BoltFfiType? type) =>
        type != null && BoltFfiBuiltin.For(type.Kind) is { IsNumeric: true };

    private string WireWriteStatement(BoltFfiType ty, string expr, string writerVar = "writer", bool isValueWriter = false)
    {
        if (WireCodec(ty) is { } codec) return $"{writerVar}.Write{codec}({expr})";

        string suffix = writerVar.StartsWith("w") && !string.Equals(writerVar, "writer", StringComparison.Ordinal) && !writerVar.EndsWith("_writer", StringComparison.Ordinal)
            ? writerVar.Substring(1) + "_"
            : string.Empty;
        string wVar = "w" + suffix;
        string itemVar = "item" + suffix;
        string keyVar = "k" + suffix;
        string valVar = "v" + suffix;
        string optVar = "val" + suffix;

        string Write(BoltFfiType? type, string name)
        {
            type ??= BoltFfiType.Void;
            string body = WireWriteStatement(type, name, wVar, isValueWriter);
            return isValueWriter
                ? $"static (ref ValueWireWriter {wVar}, {MapType(type)} {name}) => {body}"
                : $"({wVar}, {name}) => {body}";
        }

        return ty.Kind switch
        {
            BoltFfiTypeKind.Enum when IsIntegerTag(ty) => $"{writerVar}.WriteI32((int)({expr}))",
            BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum =>
                isValueWriter ? $"({expr}).Encode(ref {writerVar})" : $"({expr}).Encode({writerVar})",
            BoltFfiTypeKind.Sequence when IsBlittablePrimitive(ty.InnerType) => $"{writerVar}.WriteUnmanagedList({expr})",
            BoltFfiTypeKind.Sequence => $"{writerVar}.WriteList({expr}, {Write(ty.InnerType, itemVar)})",
            BoltFfiTypeKind.Map => $"{writerVar}.WriteMap({expr}, {Write(MapKey(ty), keyVar)}, {Write(ty.ValueType, valVar)})",
            BoltFfiTypeKind.Set => $"{writerVar}.WriteSet({expr}, {Write(ty.InnerType, itemVar)})",
            BoltFfiTypeKind.Option => $"{writerVar}.Write{OptionCodec(ty.InnerType)}({expr}, {Write(ty.InnerType, optVar)})",
            _ => $"{writerVar}.WriteI32({expr})"
        };
    }

    private static string MapType(BoltFfiType ty)
    {
        if (BoltFfiBuiltin.For(ty.Kind) is { } builtin) return builtin.ManagedType;
        return ty.Kind switch
        {
            BoltFfiTypeKind.Void => "void",
            BoltFfiTypeKind.Record => !string.IsNullOrEmpty(ty.CustomTypeName) ? ToPascal(ty.CustomTypeName) : "object",
            BoltFfiTypeKind.Enum => !string.IsNullOrEmpty(ty.CustomTypeName) ? ToPascal(ty.CustomTypeName) : "int",
            BoltFfiTypeKind.Class => !string.IsNullOrEmpty(ty.CustomTypeName) ? ToPascal(ty.CustomTypeName) : "object",
            BoltFfiTypeKind.Callback => !string.IsNullOrEmpty(ty.CustomTypeName) ? BindingNames.CallbackInterface(ToPascal(ty.CustomTypeName)) : "object",
            BoltFfiTypeKind.Option => $"{MapType(ty.InnerType ?? BoltFfiType.Void)}?",
            BoltFfiTypeKind.Sequence => $"global::System.Collections.Generic.List<{MapType(ty.InnerType ?? BoltFfiType.Void)}>",
            BoltFfiTypeKind.Map => $"global::System.Collections.Generic.Dictionary<{MapType(MapKey(ty))}, {MapType(ty.ValueType ?? BoltFfiType.Void)}>",
            BoltFfiTypeKind.Set => $"global::System.Collections.Generic.HashSet<{MapType(ty.InnerType ?? BoltFfiType.Void)}>",
            _ => !string.IsNullOrEmpty(ty.CustomTypeName) ? ToPascal(ty.CustomTypeName) : "object"
        };
    }

    private string MapNativeType(BoltFfiType ty)
    {
        return ty.Kind switch
        {
            BoltFfiTypeKind.Bool => "byte",
            BoltFfiTypeKind.Class => "nint",
            BoltFfiTypeKind.Callback => "BoltFFICallbackHandle",
            BoltFfiTypeKind.Enum when IsNativeEnum(ty) => !string.IsNullOrEmpty(ty.CustomTypeName) ? QualifyType(ty) : "int",
            _ when NeedsWireBuffer(ty) => "FfiBuf",
            _ => MapType(ty)
        };
    }

    // Native imports follow the original call ABI. A declaration role alone
    // changes the managed class used inside buffers, not the native signature.
    private bool IsNativeEnum(BoltFfiType type) =>
        type.IsCStyleEnum && !returnedErrors.Contains(ToPascal(type.CustomTypeName));

    private bool IsIntegerTag(BoltFfiType type) =>
        type.IsCStyleEnum && !IsException(ToPascal(type.CustomTypeName));

    private string OptionCodec(BoltFfiType? inner) =>
        inner != null && IsValueType(inner) ? "OptionValue" : "Option";

    private bool IsValueType(BoltFfiType ty)
    {
        if (BoltFfiBuiltin.For(ty.Kind) is { } builtin) return builtin.IsValueType;
        return ty.Kind switch
        {
            BoltFfiTypeKind.Record => true,
            BoltFfiTypeKind.Enum => (ty.IsCStyleEnum || useNativeUnions) && !IsException(ToPascal(ty.CustomTypeName)),
            _ => false
        };
    }

    private string QualifyType(BoltFfiType ty)
    {
        string typeName = !string.IsNullOrEmpty(ty.CustomTypeName) ? ToPascal(ty.CustomTypeName) : "object";
        if (typeToNamespace != null)
        {
            if (typeToNamespace.TryGetValue(typeName, out var ns) ||
                (!string.IsNullOrEmpty(ty.CustomTypeName) && typeToNamespace.TryGetValue(ty.CustomTypeName, out ns)))
            {
                if (ns.StartsWith("global::")) ns = ns.Substring("global::".Length);
                return $"global::{ns}.{typeName}";
            }
        }
        if (!string.IsNullOrWhiteSpace(targetNamespace))
        {
            string ns = targetNamespace!;
            if (ns.StartsWith("global::")) ns = ns.Substring("global::".Length);
            return $"global::{ns}.{typeName}";
        }
        return typeName;
    }
}
