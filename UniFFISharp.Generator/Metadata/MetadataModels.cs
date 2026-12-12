using System.Collections.Generic;

namespace UniFFISharp.Generator.Metadata;

public enum TypeKind
{
    UInt8,
    Int8,
    UInt16,
    Int16,
    UInt32,
    Int32,
    UInt64,
    Int64,
    Float32,
    Float64,
    Boolean,
    String,
    Bytes,
    Timestamp,
    Duration,
    Record,
    Enum,
    Interface,
    CallbackInterface,
    Option,
    Sequence,
    Map,
    Set,
    Custom
}

public class UniFFIType
{
    public TypeKind Kind { get; set; }
    public string ModulePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public UniFFIType? InnerType { get; set; }
    public UniFFIType? KeyType { get; set; }
    public UniFFIType? ValueType { get; set; }

    public static UniFFIType Primitive(TypeKind kind) => new() { Kind = kind };
}

public enum PassBy
{
    Value,
    Ref,
    MutRef
}

public class FnParamMetadata
{
    public string Name { get; set; } = string.Empty;
    public UniFFIType Type { get; set; } = new();
    public PassBy PassBy { get; set; } = PassBy.Value;
    public string? DefaultValue { get; set; }
    public string? Docstring { get; set; }
}

public class FnMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public bool IsAsync { get; set; }
    public List<FnParamMetadata> Inputs { get; set; } = new();
    public UniFFIType? ReturnType { get; set; }
    public UniFFIType? Throws { get; set; }
    public string? Docstring { get; set; }
    public ushort? Checksum { get; set; }
}

public class ConstructorMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string SelfName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public bool IsAsync { get; set; }
    public List<FnParamMetadata> Inputs { get; set; } = new();
    public UniFFIType? Throws { get; set; }
    public string? Docstring { get; set; }
    public ushort? Checksum { get; set; }
}

public class MethodMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string SelfName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public bool IsAsync { get; set; }
    public List<FnParamMetadata> Inputs { get; set; } = new();
    public UniFFIType? ReturnType { get; set; }
    public UniFFIType? Throws { get; set; }
    public string? Docstring { get; set; }
    public ushort? Checksum { get; set; }
}

public class FieldMetadata
{
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public UniFFIType Type { get; set; } = new();
    public string? Docstring { get; set; }
    public string? DefaultValue { get; set; }
}

public class RecordMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public List<FieldMetadata> Fields { get; set; } = new();
    public string? Docstring { get; set; }
}

public enum EnumShape
{
    Enum = 0,
    ErrorComplex = 1,
    ErrorFlat = 2
}

public class VariantMetadata
{
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public List<FieldMetadata> Fields { get; set; } = new();
    public string? Docstring { get; set; }
}

public class EnumMetadata
{
    internal bool IsError => Shape is EnumShape.ErrorFlat or EnumShape.ErrorComplex;
    internal bool IsFlat => Shape == EnumShape.Enum && Variants.TrueForAll(static v => v.Fields.Count == 0);

    public string ModulePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public EnumShape Shape { get; set; } = EnumShape.Enum;
    public UniFFIType? DiscrType { get; set; }
    public List<VariantMetadata> Variants { get; set; } = new();
    public bool NonExhaustive { get; set; }
    public string? Docstring { get; set; }
}

public class ObjectMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public string? Docstring { get; set; }
    public List<ConstructorMetadata> Constructors { get; set; } = new();
    public List<MethodMetadata> Methods { get; set; } = new();
}

public class NamespaceMetadata
{
    public string CrateName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public class TraitMethodMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string TraitName { get; set; } = string.Empty;
    public uint Index { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? OrigName { get; set; }
    public bool IsAsync { get; set; }
    public List<FnParamMetadata> Inputs { get; set; } = new();
    public UniFFIType? ReturnType { get; set; }
    public UniFFIType? Throws { get; set; }
    public string? Docstring { get; set; }
    public ushort? Checksum { get; set; }
}

public class CallbackInterfaceMetadata
{
    public string ModulePath { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Docstring { get; set; }
    public List<TraitMethodMetadata> Methods { get; set; } = new();
}

public class ComponentInterface
{
    public string CrateName { get; set; } = string.Empty;
    public string Namespace { get; set; } = string.Empty;
    public List<FnMetadata> Functions { get; set; } = new();
    public List<RecordMetadata> Records { get; set; } = new();
    public List<EnumMetadata> Enums { get; set; } = new();
    public List<ObjectMetadata> Objects { get; set; } = new();
    public List<CallbackInterfaceMetadata> CallbackInterfaces { get; set; } = new();
    public List<string> DiscoveredSymbols { get; set; } = new();
    public List<string> AllExports { get; set; } = new();

    public bool IsEmpty => Functions.Count == 0 &&
                           Records.Count == 0 &&
                           Enums.Count == 0 &&
                           Objects.Count == 0 &&
                           CallbackInterfaces.Count == 0;

    // Component models are mutable and can be reused between generator calls.
    public bool IsFlatEnum(string name)
    {
        foreach (var e in Enums)
            if (e.Name == name && e.IsFlat) return true;
        return false;
    }
}
