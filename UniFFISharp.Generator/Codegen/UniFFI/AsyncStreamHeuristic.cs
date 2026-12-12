using System;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public class AsyncStreamDescriptor
{
    public MethodMetadata NextMethod { get; }
    public UniFFIType ItemType { get; }
    public string CSharpItemType { get; }
    public bool IsValueType { get; }

    public AsyncStreamDescriptor(MethodMetadata nextMethod, UniFFIType itemType, string csharpItemType, bool isValueType)
    {
        NextMethod = nextMethod;
        ItemType = itemType;
        CSharpItemType = csharpItemType;
        IsValueType = isValueType;
    }
}

public static class AsyncStreamHeuristic
{
    public static AsyncStreamDescriptor? Detect(ObjectMetadata obj, ComponentInterface ci, bool useNativeUnions = false)
    {
        if (FindNext(obj) is not { } stream) return null;
        return new AsyncStreamDescriptor(stream.Method, stream.Item, TypeHelper.ToCSharpType(stream.Item),
            TypeHelper.IsCSharpValueType(stream.Item, ci, useNativeUnions));
    }

    internal static (MethodMetadata Method, UniFFIType Item)? FindNext(ObjectMetadata obj)
    {
        foreach (var method in obj.Methods)
        {
            if (method.IsAsync && method.Inputs.Count == 0 &&
                method.ReturnType is { Kind: TypeKind.Option, InnerType: { } item } &&
                (string.Equals(method.Name, "next", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(method.OrigName, "next", StringComparison.OrdinalIgnoreCase)))
                return (method, item);
        }
        return null;
    }
}
