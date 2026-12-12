using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Arbitration;

namespace UniFFISharp.Generator.Codegen;

// Keep direct dispatch candidates in declaration order for both callback ABIs.
internal readonly struct CallbackDispatch(IReadOnlyList<CallbackImplementationInfo>? candidates, string targetNamespace)
{
    internal string[] Implementations(string contract)
    {
        if (candidates == null || candidates.Count == 0) return Array.Empty<string>();
        string qualified = $"{targetNamespace}.{contract}";
        string global = $"global::{qualified}";
        return candidates
            .Where(c => c.ImplementedInterfaces.Any(i => i == contract || i == qualified || i == global))
            .Select(c => c.FullyQualifiedTypeName)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }
}
