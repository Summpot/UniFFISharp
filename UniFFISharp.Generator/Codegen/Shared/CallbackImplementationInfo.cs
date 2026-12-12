using System;
using System.Collections.Generic;

namespace UniFFISharp.Generator.Arbitration;

public sealed class CallbackImplementationInfo : IEquatable<CallbackImplementationInfo>
{
    public string FullyQualifiedTypeName { get; }
    public string TypeName { get; }
    public bool IsSealed { get; }
    public List<string> ImplementedInterfaces { get; }

    public CallbackImplementationInfo(
        string fullyQualifiedTypeName,
        string typeName,
        bool isSealed,
        List<string> implementedInterfaces)
    {
        FullyQualifiedTypeName = fullyQualifiedTypeName ?? string.Empty;
        TypeName = typeName ?? string.Empty;
        IsSealed = isSealed;
        ImplementedInterfaces = implementedInterfaces ?? new List<string>();
    }

    public bool Equals(CallbackImplementationInfo? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (!string.Equals(FullyQualifiedTypeName, other.FullyQualifiedTypeName, StringComparison.Ordinal) ||
            !string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) ||
            IsSealed != other.IsSealed ||
            ImplementedInterfaces.Count != other.ImplementedInterfaces.Count)
        {
            return false;
        }

        for (int i = 0; i < ImplementedInterfaces.Count; i++)
        {
            if (!string.Equals(ImplementedInterfaces[i], other.ImplementedInterfaces[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as CallbackImplementationInfo);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = StringComparer.Ordinal.GetHashCode(FullyQualifiedTypeName);
            hash = (hash * 397) ^ IsSealed.GetHashCode();
            hash = (hash * 397) ^ ImplementedInterfaces.Count.GetHashCode();
            foreach (var iface in ImplementedInterfaces)
            {
                hash = (hash * 397) ^ (iface != null ? StringComparer.Ordinal.GetHashCode(iface) : 0);
            }
            return hash;
        }
    }
}
