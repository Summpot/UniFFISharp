using System;

namespace UniFFISharp.Generator.Arbitration;

public sealed class UserPartialMethodInfo : IEquatable<UserPartialMethodInfo>
{
    public string ContainingNamespace { get; }
    public string ContainingTypeName { get; }
    public string MethodName { get; }
    public int ParameterCount { get; }
    public InteropEngine Engine { get; }
    public bool HasExplicitOverride { get; }
    public bool SuppressGCTransition { get; }

    public UserPartialMethodInfo(
        string containingNamespace,
        string containingTypeName,
        string methodName,
        int parameterCount,
        InteropEngine engine,
        bool hasExplicitOverride,
        bool suppressGCTransition = false)
    {
        ContainingNamespace = containingNamespace ?? string.Empty;
        ContainingTypeName = containingTypeName ?? string.Empty;
        MethodName = methodName ?? string.Empty;
        ParameterCount = parameterCount;
        Engine = engine;
        HasExplicitOverride = hasExplicitOverride;
        SuppressGCTransition = suppressGCTransition;
    }

    public bool Equals(UserPartialMethodInfo? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.Equals(ContainingNamespace, other.ContainingNamespace, StringComparison.Ordinal) &&
               string.Equals(ContainingTypeName, other.ContainingTypeName, StringComparison.Ordinal) &&
               string.Equals(MethodName, other.MethodName, StringComparison.Ordinal) &&
               ParameterCount == other.ParameterCount &&
               Engine == other.Engine &&
               HasExplicitOverride == other.HasExplicitOverride &&
               SuppressGCTransition == other.SuppressGCTransition;
    }

    public override bool Equals(object? obj) => Equals(obj as UserPartialMethodInfo);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(ContainingNamespace);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(ContainingTypeName);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(MethodName);
            hash = hash * 31 + ParameterCount.GetHashCode();
            hash = hash * 31 + Engine.GetHashCode();
            hash = hash * 31 + HasExplicitOverride.GetHashCode();
            hash = hash * 31 + SuppressGCTransition.GetHashCode();
            return hash;
        }
    }
}
