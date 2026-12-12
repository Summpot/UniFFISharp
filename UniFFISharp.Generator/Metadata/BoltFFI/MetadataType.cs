using System.Runtime.CompilerServices;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

public enum BoltFfiTypeKind
{
    Void,
    Bool,
    Int8,
    UInt8,
    Int16,
    UInt16,
    Int32,
    UInt32,
    Int64,
    UInt64,
    Float32,
    Float64,
    String,
    Bytes,
    Duration,
    DateTime,
    Guid,
    Uri,
    Record,
    Enum,
    Class,
    Callback,
    Option,
    Sequence,
    Map,
    Set,
    Custom
}

public sealed class BoltFfiType
{
    public BoltFfiTypeKind Kind { get; set; }
    public string CustomTypeName { get; set; } = string.Empty;
    public BoltFfiType? InnerType { get; set; }
    public BoltFfiType? KeyType { get; set; }
    public BoltFfiType? ValueType { get; set; }
    public bool IsDirectRecord { get; set; } = true;
    public bool IsCStyleEnum { get; set; } = true;
    public bool IsDirectVec { get; set; }

    public static BoltFfiType Void => new() { Kind = BoltFfiTypeKind.Void };
    public static BoltFfiType Primitive(BoltFfiTypeKind kind) => new() { Kind = kind };
    public static BoltFfiType Class(string className) => new() { Kind = BoltFfiTypeKind.Class, CustomTypeName = className };

    private static BoltFfiType Named(BoltFfiTypeKind kind, JsonNode name)
        => new() { Kind = kind, CustomTypeName = name.ToString() ?? string.Empty };

    private static BoltFfiType Option(BoltFfiType inner)
        => new() { Kind = BoltFfiTypeKind.Option, InnerType = inner };

    private static BoltFfiType Sequence(BoltFfiType inner, bool direct = false)
        => new() { Kind = BoltFfiTypeKind.Sequence, InnerType = inner, IsDirectVec = direct };

    public static BoltFfiType FromJson(JsonNode? node)
    {
        if (node == null) return Void;
        if (node is JsonString str) return ParsePrimitive(str.Value);
        if (node["Primitive"] is { } primitive) return ParsePrimitive(primitive.AsString());
        if (node["Record"] is { } record) return Named(BoltFfiTypeKind.Record, record);
        if (node["Enum"] is { } en) return Named(BoltFfiTypeKind.Enum, en);
        if (node["Class"] is { } cls) return Named(BoltFfiTypeKind.Class, cls);
        if (node["Callback"] is { } callback) return Named(BoltFfiTypeKind.Callback, callback);
        RuntimeHelpers.EnsureSufficientExecutionStack();
        if ((node["Option"] ?? node["Optional"]) is { } option) return Option(FromJson(option));
        if ((node["Vec"] ?? node["Sequence"]) is { } seq) return Sequence(FromJson(seq));
        if (node["Map"] is { } map)
        {
            return new BoltFfiType
            {
                Kind = BoltFfiTypeKind.Map,
                KeyType = FromJson(map["key"]),
                ValueType = FromJson(map["value"])
            };
        }
        if (node["Set"] is { } set) return new() { Kind = BoltFfiTypeKind.Set, InnerType = FromJson(set) };
        if (node["Builtin"] is { } builtin) return Builtin(builtin.AsString()) ?? Primitive(BoltFfiTypeKind.Bytes);
        if (node["Custom"] is { } custom) return Named(BoltFfiTypeKind.Custom, custom);
        return node is JsonObject ? Named(BoltFfiTypeKind.Custom, node) : Void;
    }

    public static BoltFfiType FromDirectValue(JsonNode? node)
    {
        if (node == null) return Primitive(BoltFfiTypeKind.Int32);
        if (node is JsonString str) return ParsePrimitive(str.Value);
        if (node["ty"] is { } type) return FromJson(type);
        if (node["Primitive"] is { } primitive) return ParsePrimitive(primitive.AsString());
        if (node["Record"] is { } record) return Named(BoltFfiTypeKind.Record, record);
        if (node["Class"] is { } cls) return Named(BoltFfiTypeKind.Class, cls);
        if (node["Enum"] is { } en) return Named(BoltFfiTypeKind.Enum, en);
        if (node["Callback"] is { } callback) return Named(BoltFfiTypeKind.Callback, callback);
        if (node["Custom"] is { } custom) return Named(BoltFfiTypeKind.Custom, custom);
        return ParsePrimitive(node.AsString());
    }

    private static BoltFfiType Direct(JsonNode node) => FromDirectValue(node["ty"] ?? node);
    private static BoltFfiType Encoded(JsonNode node) => FromJson(node["ty"] ?? node);
    private static BoltFfiType DirectVec(JsonNode node) => Sequence(FromDirectValue(node["element"] ?? node), direct: true);
    private static BoltFfiType EncodedVec(JsonNode node) => Sequence(FromJson(node["element"] ?? node["ty"] ?? node));

    public static BoltFfiType FromParamPlan(JsonNode? node) => FromParamPayload(node);

    public static BoltFfiType FromParamPayload(JsonNode? node) => ReadParamPayload(node, out _);

    internal static BoltFfiType ReadParamPayload(JsonNode? node, out bool transfersClass)
    {
        transfersClass = false;
        if (node == null) return Primitive(BoltFfiTypeKind.Bytes);

        // Top-level handles win. Inside Value, ordinary payloads take priority.
        // Only the selected handle can transfer ownership.
        if (node["Value"] is { } value && (Payload(value) ?? Handle(value, out transfersClass)) is { } nested)
            return nested;
        return Handle(node, out transfersClass) ?? Payload(node) ?? FromJson(node);
    }

    private static BoltFfiType? Handle(JsonNode node, out bool transfersClass)
    {
        transfersClass = false;
        var handle = node["Handle"];
        var target = handle?["target"];
        if (target?["Callback"] is { } callback) return Named(BoltFfiTypeKind.Callback, callback);
        if (target?["Class"] is not { } cls) return null;
        transfersClass = handle?["receive"]?.AsString() == "ByValue";
        return Named(BoltFfiTypeKind.Class, cls);
    }

    private static BoltFfiType? Payload(JsonNode node)
    {
        if (node["Direct"] is { } direct) return Direct(direct);
        if (node["Encoded"] is { } encoded) return Encoded(encoded);
        if (node["DirectVec"] is { } directVec) return DirectVec(directVec);
        if (node["EncodedVec"] is { } encodedVec) return EncodedVec(encodedVec);
        if (node["ScalarOption"] is { } scalar)
            return Option(ParsePrimitive(scalar["primitive"]?.AsString() ?? scalar.AsString()));
        if (node["DirectOption"] is { } directOpt)
            return Option(FromDirectValue(directOpt["ty"] ?? directOpt["element"] ?? directOpt));
        if (node["EncodedOption"] is { } encodedOpt)
            return Option(FromJson(encodedOpt["ty"] ?? encodedOpt["element"] ?? encodedOpt));
        return null;
    }

    internal static BoltFfiType? FromError(JsonNode error)
    {
        if ((error["EncodedViaReturnSlot"] ?? error["EncodedViaOutPointer"] ?? error["Payload"]) is { } payload)
            return Encoded(payload);
        if (error["Custom"] is { } custom) return FromJson(custom);
        return error["Enum"] != null || error["Record"] != null ? FromJson(error) : null;
    }

    internal static BoltFfiType FromReturn(JsonNode? returns)
    {
        if (returns?["ty"] is { } type) return FromJson(type);
        if (returns?["plan"] is not { } plan) return FromJson(returns?["Value"]);
        if (plan["Void"] != null || plan is JsonString { Value: "Void" }) return Void;

        // Keep the wire format's ordering even for plans with multiple tags.
        if (plan["DirectViaReturnSlot"] is { } direct) return Direct(direct);
        if (plan["EncodedViaReturnSlot"] is { } encoded) return Encoded(encoded);
        if (plan["HandleViaReturnSlot"] is { } handle) return FromJson(handle["target"] ?? handle);
        if (plan["DirectViaOutPointer"] is { } directOut) return Direct(directOut);
        if (plan["EncodedViaOutPointer"] is { } encodedOut) return Encoded(encodedOut);
        if (plan["HandleViaOutPointer"] is { } handleOut) return FromJson(handleOut["target"] ?? handleOut);
        if ((plan["DirectVecViaReturnSlot"] ?? plan["DirectVecViaOutPointer"]) is { } directVec)
            return DirectVec(directVec);
        if ((plan["EncodedVecViaReturnSlot"] ?? plan["EncodedVecViaOutPointer"]) is { } encodedVec)
            return EncodedVec(encodedVec);
        return Void;
    }

    public static BoltFfiType ParsePrimitive(string? primName)
    {
        return primName switch
        {
            "Bool" => Primitive(BoltFfiTypeKind.Bool),
            "I8" => Primitive(BoltFfiTypeKind.Int8),
            "U8" => Primitive(BoltFfiTypeKind.UInt8),
            "I16" => Primitive(BoltFfiTypeKind.Int16),
            "U16" => Primitive(BoltFfiTypeKind.UInt16),
            "I32" => Primitive(BoltFfiTypeKind.Int32),
            "U32" => Primitive(BoltFfiTypeKind.UInt32),
            "I64" => Primitive(BoltFfiTypeKind.Int64),
            "U64" => Primitive(BoltFfiTypeKind.UInt64),
            "F32" => Primitive(BoltFfiTypeKind.Float32),
            "F64" => Primitive(BoltFfiTypeKind.Float64),
            _ => Builtin(primName) ?? Void
        };
    }

    private static BoltFfiType? Builtin(string? name) => name switch
    {
        "String" => Primitive(BoltFfiTypeKind.String),
        "Bytes" => Primitive(BoltFfiTypeKind.Bytes),
        "Duration" => Primitive(BoltFfiTypeKind.Duration),
        "DateTime" => Primitive(BoltFfiTypeKind.DateTime),
        "Guid" => Primitive(BoltFfiTypeKind.Guid),
        "Uri" => Primitive(BoltFfiTypeKind.Uri),
        _ => null
    };
}
