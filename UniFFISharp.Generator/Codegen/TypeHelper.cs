using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static class TypeHelper
{
    public static string SanitizeIdentifier(string name, string fallback = "UniffiItem")
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;

        var sb = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        string result = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(result)) return fallback;

        if (char.IsDigit(result[0]))
        {
            result = "_" + result;
        }

        return result;
    }

    public static string EscapeStringLiteral(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        bool needsEscape = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' || c == '"' || c == '\r' || c == '\n' || c == '\t' || c == '\0')
            {
                needsEscape = true;
                break;
            }
        }
        if (!needsEscape) return value;

        var sb = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                case '\0': sb.Append("\\0"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    public static string ToPascalCase(string name) => BindingNames.ToPascalCase(name);

    public static string ToCamelCase(string name) => BindingNames.ToCamelCase(name);

    public static string EscapeIdentifier(string name) => BindingNames.EscapeIdentifier(name);

    // Type names, converters and wire sizes must agree on the owning crate.
    internal static (string Owner, string Current)? ExternalCrate(UniFFIType type, string? currentCrate)
    {
        if (string.IsNullOrEmpty(currentCrate) || string.IsNullOrEmpty(type.ModulePath))
            return null;

        string owner = BindingNames.CrateFromModulePath(type.ModulePath);
        string current = BindingNames.NormalizeCrate(currentCrate!);
        return string.Equals(owner, current, StringComparison.OrdinalIgnoreCase) ? null : (owner, current);
    }

    private static string GetExternalPrefix(UniFFIType type, string? currentCrate, Func<string, string>? namespaceResolver)
    {
        if (ExternalCrate(type, currentCrate) is not { } crates) return string.Empty;
        if (namespaceResolver == null) return ToPascalCase(crates.Owner) + ".";

        string target = namespaceResolver(crates.Owner);
        string current = namespaceResolver(crates.Current);
        return string.IsNullOrEmpty(target) || string.Equals(target, current, StringComparison.OrdinalIgnoreCase)
            ? string.Empty : target + ".";
    }

    public static string ToCSharpType(UniFFIType type, string? currentCrate = null, Func<string, string>? namespaceResolver = null)
    {
        string prefix = GetExternalPrefix(type, currentCrate, namespaceResolver);
        if (NumericBinding.For(type.Kind) is { } number) return number.Keyword;
        return type.Kind switch
        {
            TypeKind.Boolean => "bool",
            TypeKind.String => "string",
            TypeKind.Bytes => "byte[]",
            TypeKind.Record or TypeKind.Enum or TypeKind.Interface or TypeKind.Custom => prefix + ToPascalCase(type.Name),
            TypeKind.CallbackInterface => prefix + BindingNames.CallbackInterface(ToPascalCase(type.Name)),
            TypeKind.Option => ToCSharpType(type.InnerType!, currentCrate, namespaceResolver) + "?",
            TypeKind.Sequence => $"List<{ToCSharpType(type.InnerType!, currentCrate, namespaceResolver)}>",
            TypeKind.Map => $"Dictionary<{ToCSharpType(type.KeyType!, currentCrate, namespaceResolver)}, {ToCSharpType(type.ValueType!, currentCrate, namespaceResolver)}>",
            TypeKind.Set => $"HashSet<{ToCSharpType(type.InnerType!, currentCrate, namespaceResolver)}>",
            TypeKind.Timestamp => "DateTimeOffset",
            TypeKind.Duration => "TimeSpan",
            _ => "object"
        };
    }

    public static string ToFfiType(UniFFIType type) => type.Kind switch
    {
        TypeKind.Boolean => "sbyte",
        TypeKind.Interface => "IntPtr",
        TypeKind.CallbackInterface => "ulong",
        _ => NumericBinding.For(type.Kind)?.Keyword ?? "RustBuffer"
    };

    public static bool IsFfiPrimitive(UniFFIType type) => NumericBinding.For(type.Kind).HasValue;

    public static bool IsStreamPrimitive(UniFFIType type) => NumericBinding.IsScalar(type.Kind);

    public static bool TryGetFixedAllocationSize(UniFFIType type, out int size)
    {
        size = type.Kind switch
        {
            TypeKind.Boolean => 1,
            TypeKind.Timestamp or TypeKind.Duration => 12,
            _ => NumericBinding.For(type.Kind)?.Width ?? 0
        };
        return size != 0;
    }

    public static bool IsCSharpValueType(UniFFIType type, ComponentInterface? ci = null, bool useNativeUnions = false) =>
        NumericBinding.IsScalar(type.Kind) ||
        type.Kind is TypeKind.Timestamp or TypeKind.Duration or TypeKind.Record ||
        type.Kind == TypeKind.Enum && ci != null && (ci.IsFlatEnum(type.Name) || useNativeUnions);

    private static string? BuiltinIdentifier(TypeKind kind)
    {
        if (kind == TypeKind.Bytes) return "ByteArray";
        if (NumericBinding.IsScalar(kind) || kind is TypeKind.String or TypeKind.Timestamp or TypeKind.Duration)
            return kind.ToString();
        return null;
    }

    internal static string? ContainerIdentifier(UniFFIType type) => type.Kind switch
    {
        TypeKind.Option => $"Optional{ToTypeIdentifier(type.InnerType!)}",
        TypeKind.Sequence => $"Sequence{ToTypeIdentifier(type.InnerType!)}",
        TypeKind.Map => $"Map{ToTypeIdentifier(type.KeyType!)}_{ToTypeIdentifier(type.ValueType!)}",
        TypeKind.Set => $"Set{ToTypeIdentifier(type.InnerType!)}",
        _ => null
    };

    public static string ToTypeIdentifier(UniFFIType type) =>
        BuiltinIdentifier(type.Kind) ?? ContainerIdentifier(type) ?? (type.Kind switch
        {
            TypeKind.Record or TypeKind.Enum or TypeKind.Interface or TypeKind.CallbackInterface or TypeKind.Custom =>
                ToPascalCase(type.Name),
            _ => "Object"
        });

    public static string ConverterClassName(UniFFIType type, string? currentCrate = null, Func<string, string>? namespaceResolver = null)
    {
        string prefix = GetExternalPrefix(type, currentCrate, namespaceResolver);
        string? identifier = BuiltinIdentifier(type.Kind) ?? ContainerIdentifier(type);
        return identifier == null ? $"{prefix}FfiConverterType{ToPascalCase(type.Name)}" : $"FfiConverter{identifier}";
    }

    public static string ConverterInstance(UniFFIType type, string? currentCrate = null, Func<string, string>? namespaceResolver = null)
    {
        return $"{ConverterClassName(type, currentCrate, namespaceResolver)}.INSTANCE";
    }

    public static string ConverterReadExpr(UniFFIType type, string streamVar, string? currentCrate = null, Func<string, string>? namespaceResolver = null)
    {
        return IsStreamPrimitive(type)
            ? $"{ConverterClassName(type, currentCrate, namespaceResolver)}.ReadStatic(ref {streamVar})"
            : $"{ConverterInstance(type, currentCrate, namespaceResolver)}.Read(ref {streamVar})";
    }

    public static string ConverterWriteExpr(UniFFIType type, string valueExpr, string streamVar, string? currentCrate = null, Func<string, string>? namespaceResolver = null)
    {
        return IsStreamPrimitive(type)
            ? $"{ConverterClassName(type, currentCrate, namespaceResolver)}.WriteStatic({valueExpr}, ref {streamVar})"
            : $"{ConverterInstance(type, currentCrate, namespaceResolver)}.Write({valueExpr}, ref {streamVar})";
    }

    public static string FutureSuffix(UniFFIType? returnType)
    {
        if (returnType == null) return "void";
        if (returnType.Kind is TypeKind.Interface or TypeKind.CallbackInterface) return "u64";
        return NumericBinding.For(returnType.Kind)?.FutureSuffix ?? "rust_buffer";
    }

    public static string FutureCompleteFfiType(UniFFIType? returnType)
    {
        if (returnType == null) return "void";
        // Preserve the existing public helper's buffered boolean future convention.
        return returnType.Kind == TypeKind.Boolean ? "RustBuffer" : ToFfiType(returnType);
    }

    public static bool TryGetFixedAllocationSize(UniFFIType type, ComponentInterface? ci, out int size)
        => new FixedSizeResolver(ci).TryGetSize(type, out size);

    internal sealed class FixedSizeResolver(ComponentInterface? component)
    {
        private HashSet<string>? _flatEnumNames;
        private Dictionary<string, RecordMetadata>? _records;
        private readonly Dictionary<string, int> _sizes = new(StringComparer.Ordinal);

        public bool TryGetSize(UniFFIType type, out int size)
        {
            if (type.Kind is TypeKind.Interface or TypeKind.CallbackInterface)
            {
                size = 8;
                return true;
            }
            if (type.Kind is TypeKind.Record or TypeKind.Enum && ExternalCrate(type, component?.CrateName) != null)
            {
                size = 0;
                return false;
            }
            if (type.Kind == TypeKind.Enum && component != null)
            {
                _flatEnumNames ??= new HashSet<string>(
                    component.Enums.Where(e => e.IsFlat).Select(e => e.Name), StringComparer.Ordinal);
                size = _flatEnumNames.Contains(type.Name) ? 4 : 0;
                return size != 0;
            }
            if (type.Kind != TypeKind.Record || component == null)
                return TryGetFixedAllocationSize(type, out size);

            if (_sizes.TryGetValue(type.Name, out int cached))
            {
                size = Math.Max(cached, 0);
                return cached >= 0;
            }

            if (_records == null)
            {
                _records = new Dictionary<string, RecordMetadata>(StringComparer.Ordinal);
                foreach (var record in component.Records)
                    if (!_records.ContainsKey(record.Name)) _records.Add(record.Name, record);
            }

            // A record encountered again on the current path has no finite fixed size.
            _sizes[type.Name] = -1;
            size = 0;
            if (!_records.TryGetValue(type.Name, out var definition)) return false;

            int total = 0;
            foreach (var field in definition.Fields)
            {
                if (!TryGetSize(field.Type, out int fieldSize) || fieldSize > int.MaxValue - total)
                    return false;
                total += fieldSize;
            }
            _sizes[type.Name] = size = total;
            return true;
        }
    }
}
