using System;

namespace UniFFISharp.Generator.Arbitration;

public sealed class UserTypePreferenceInfo : IEquatable<UserTypePreferenceInfo>
{
    public string ContainingNamespace { get; }
    public string TypeName { get; }
    public InteropEngine Engine { get; }

    public UserTypePreferenceInfo(string containingNamespace, string typeName, InteropEngine engine)
    {
        ContainingNamespace = containingNamespace ?? string.Empty;
        TypeName = typeName ?? string.Empty;
        Engine = engine;
    }

    public bool Equals(UserTypePreferenceInfo? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.Equals(ContainingNamespace, other.ContainingNamespace, StringComparison.Ordinal) &&
               string.Equals(TypeName, other.TypeName, StringComparison.Ordinal) &&
               Engine == other.Engine;
    }

    public override bool Equals(object? obj) => Equals(obj as UserTypePreferenceInfo);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = 17;
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(ContainingNamespace);
            hash = hash * 31 + StringComparer.Ordinal.GetHashCode(TypeName);
            hash = hash * 31 + Engine.GetHashCode();
            return hash;
        }
    }
}
