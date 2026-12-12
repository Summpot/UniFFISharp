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

    private string WireReadExpr(BoltFfiType ty, string readerVar = "reader")
    {
        if (WireCodec(ty) is { } codec) return $"{readerVar}.Read{codec}()";

        string elemVar = readerVar == "reader" ? "r" : (readerVar.StartsWith("r") ? readerVar + "_" : "r");
        string keyVar = readerVar == "reader" ? "rk" : readerVar + "k";
        string valVar = readerVar == "reader" ? "rv" : readerVar + "v";

        return ty.Kind switch
        {
            BoltFfiTypeKind.Enum when IsIntegerTag(ty) => $"({QualifyType(ty)}){readerVar}.ReadI32()",
            BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum => $"{QualifyType(ty)}.Decode(ref {readerVar})",
            BoltFfiTypeKind.Sequence when ty.IsDirectVec => $"{readerVar}.ReadDirectList<{ty.InnerType?.Kind switch { BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum => QualifyType(ty.InnerType), _ => MapType(ty.InnerType ?? BoltFfiType.Void) }}>()",
            BoltFfiTypeKind.Sequence when IsBlittablePrimitive(ty.InnerType) => $"{readerVar}.ReadUnmanagedList<{MapType(ty.InnerType!)}>()",
            BoltFfiTypeKind.Sequence when ty.InnerType?.Kind == BoltFfiTypeKind.String => $"{readerVar}.ReadStringList()",
            BoltFfiTypeKind.Sequence when ty.InnerType?.Kind == BoltFfiTypeKind.Record => $"{QualifyType(ty.InnerType)}.DecodeList(ref {readerVar})",
            BoltFfiTypeKind.Sequence when ty.InnerType?.Kind == BoltFfiTypeKind.Enum && !IsIntegerTag(ty.InnerType) => $"{QualifyType(ty.InnerType)}.DecodeList(ref {readerVar})",
            BoltFfiTypeKind.Sequence => $"{readerVar}.ReadList(static (ref WireReader {elemVar}) => {WireReadExpr(ty.InnerType ?? BoltFfiType.Void, elemVar)})",
            BoltFfiTypeKind.Map => $"{readerVar}.ReadMap(static (ref WireReader {keyVar}) => {WireReadExpr(ty.KeyType ?? BoltFfiType.Primitive(BoltFfiTypeKind.String), keyVar)}, static (ref WireReader {valVar}) => {WireReadExpr(ty.ValueType ?? BoltFfiType.Void, valVar)})",
            BoltFfiTypeKind.Set => $"{readerVar}.ReadSet(static (ref WireReader {elemVar}) => {WireReadExpr(ty.InnerType ?? BoltFfiType.Void, elemVar)})",
            BoltFfiTypeKind.Option => $"{readerVar}.Read{OptionCodec(ty.InnerType)}(static (ref WireReader {elemVar}) => {WireReadExpr(ty.InnerType ?? BoltFfiType.Void, elemVar)})",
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

        BoltFfiType innerTy = ty.InnerType ?? BoltFfiType.Void;
        BoltFfiType keyTy = ty.KeyType ?? BoltFfiType.Primitive(BoltFfiTypeKind.String);
        BoltFfiType valueTy = ty.ValueType ?? BoltFfiType.Void;

        string BuildLambda(BoltFfiType argTy, string argName, string body) =>
            isValueWriter
                ? $"static (ref ValueWireWriter {wVar}, {MapType(argTy)} {argName}) => {body}"
                : $"({wVar}, {argName}) => {body}";

        return ty.Kind switch
        {
            BoltFfiTypeKind.Enum when IsIntegerTag(ty) => $"{writerVar}.WriteI32((int)({expr}))",
            BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum =>
                isValueWriter ? $"({expr}).Encode(ref {writerVar})" : $"({expr}).Encode({writerVar})",
            BoltFfiTypeKind.Sequence when IsBlittablePrimitive(ty.InnerType) => $"{writerVar}.WriteUnmanagedList({expr})",
            BoltFfiTypeKind.Sequence => $"{writerVar}.WriteList({expr}, {BuildLambda(innerTy, itemVar, WireWriteStatement(innerTy, itemVar, wVar, isValueWriter))})",
            BoltFfiTypeKind.Map => $"{writerVar}.WriteMap({expr}, {BuildLambda(keyTy, keyVar, WireWriteStatement(keyTy, keyVar, wVar, isValueWriter))}, {BuildLambda(valueTy, valVar, WireWriteStatement(valueTy, valVar, wVar, isValueWriter))})",
            BoltFfiTypeKind.Set => $"{writerVar}.WriteSet({expr}, {BuildLambda(innerTy, itemVar, WireWriteStatement(innerTy, itemVar, wVar, isValueWriter))})",
            BoltFfiTypeKind.Option => $"{writerVar}.Write{OptionCodec(innerTy)}({expr}, {BuildLambda(innerTy, optVar, WireWriteStatement(innerTy, optVar, wVar, isValueWriter))})",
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
            BoltFfiTypeKind.Callback => !string.IsNullOrEmpty(ty.CustomTypeName) ? $"I{ToPascal(ty.CustomTypeName).TrimStart('@')}" : "object",
            BoltFfiTypeKind.Option => $"{MapType(ty.InnerType ?? BoltFfiType.Void)}?",
            BoltFfiTypeKind.Sequence => $"global::System.Collections.Generic.List<{MapType(ty.InnerType ?? BoltFfiType.Void)}>",
            BoltFfiTypeKind.Map => $"global::System.Collections.Generic.Dictionary<{MapType(ty.KeyType ?? BoltFfiType.Primitive(BoltFfiTypeKind.String))}, {MapType(ty.ValueType ?? BoltFfiType.Void)}>",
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
