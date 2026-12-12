using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Arbitration;

namespace UniFFISharp.Generator.Codegen;

// Keep direct dispatch candidates in declaration order for both callback ABIs.
internal readonly struct CallbackDispatch(IReadOnlyList<CallbackImplementationInfo>? candidates, string targetNamespace)
{
    // Only the public interface and partial hook expose named inputs. Private
    // Cdecl bridges can use the slot index without reserving any user names.
    internal static string Argument(int index) => $"__arg{index}";

    internal static string HookParameters(string contract, string inputs, string? resultType, ParameterNames names)
    {
        var parameters = new List<string> { $"{contract} {names.Generated("target")}" };
        if (inputs.Length > 0) parameters.Add(inputs);
        if (resultType != null) parameters.Add($"ref {resultType} {names.Generated("result")}");
        parameters.Add($"ref bool {names.Generated("handled")}");
        return string.Join(", ", parameters);
    }

    internal readonly struct Target(string typeName, bool isSealed, int index)
    {
        internal string TypeName { get; } = typeName;
        internal string Local { get; } = $"direct{index}";

        internal string Condition(string receiver)
        {
            string pattern = $"{receiver} is {TypeName} {Local}";
            // A derived type may reimplement the interface without overriding
            // the candidate method. Let it match its own branch or the fallback.
            return isSealed ? pattern : $"{pattern} && ((object){receiver}).GetType() == typeof({TypeName})";
        }
    }

    internal Target[] Implementations(string contract)
    {
        if (candidates == null || candidates.Count == 0) return Array.Empty<Target>();
        string qualified = $"{targetNamespace}.{contract}";
        string global = $"global::{qualified}";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var targets = new List<Target>();
        foreach (var candidate in candidates)
        {
            if (candidate.ImplementedInterfaces.Any(i => i == contract || i == qualified || i == global) &&
                seen.Add(candidate.FullyQualifiedTypeName))
                targets.Add(new Target(candidate.FullyQualifiedTypeName, candidate.IsSealed, targets.Count));
        }
        return targets.ToArray();
    }
}
