using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Arbitration;

namespace UniFFISharp.Generator;

internal static class CallbackTargets
{
    // A short, unresolved interface name cannot distinguish two generated
    // contracts. Leave it on the interface fallback. Qualified entries retain
    // their namespace and can still be dispatched directly.
    internal static IReadOnlyList<CallbackImplementationInfo> Select(
        IReadOnlyList<CallbackImplementationInfo> candidates, IReadOnlyList<ExtractedLibraryMetadata> libraries)
    {
        if (candidates.Count == 0) return candidates;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in CallbackNames(libraries))
        {
            string contract = BindingNames.CallbackInterface(name);
            if (!seen.Add(contract)) ambiguous.Add(contract);
        }
        if (ambiguous.Count == 0) return candidates;

        var result = new List<CallbackImplementationInfo>();
        foreach (var candidate in candidates)
        {
            var matches = candidate.ImplementedInterfaces.Where(i => !ambiguous.Contains(i)).ToList();
            if (matches.Count == 0) continue;
            result.Add(new CallbackImplementationInfo(candidate.FullyQualifiedTypeName, candidate.TypeName,
                candidate.IsSealed, matches));
        }
        return result;
    }

    private static IEnumerable<string> CallbackNames(IReadOnlyList<ExtractedLibraryMetadata> libraries)
    {
        foreach (var library in libraries)
        {
            foreach (var component in library.ComponentInterfaces)
            foreach (var callback in component.CallbackInterfaces)
                yield return BindingNames.ToPascalCase(callback.Name);

            foreach (var envelope in library.BoltEnvelopes)
            {
                if (envelope.Bindings.Native is not { } native) continue;
                foreach (var declaration in native.Decls)
                    if (declaration.Callback is { } callback) yield return callback.Name.ToPascalCase();
            }
        }
    }
}
