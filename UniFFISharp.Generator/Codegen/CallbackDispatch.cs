using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Arbitration;

namespace UniFFISharp.Generator.Codegen;

// Keep direct dispatch candidates in declaration order for both callback ABIs.
internal static class CallbackDispatch
{
    internal static string[] Implementations(IReadOnlyList<CallbackImplementationInfo>? candidates, string contract)
    {
        if (candidates == null || candidates.Count == 0) return Array.Empty<string>();
        string suffix = "." + contract;
        return candidates
            .Where(c => c.ImplementedInterfaces.Any(i => i == contract || i.EndsWith(suffix, StringComparison.Ordinal)))
            .Select(c => c.FullyQualifiedTypeName)
            .ToArray();
    }
}
