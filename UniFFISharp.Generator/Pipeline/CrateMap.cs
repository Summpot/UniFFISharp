using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator;

/// <summary>Component routing for one native library, in metadata order.</summary>
internal sealed class CrateMap
{
    private readonly NamespaceConfig namespaces;
    private readonly Dictionary<string, string> crateNamespaces = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> symbolOwners = new(StringComparer.OrdinalIgnoreCase);
    internal IReadOnlyList<ComponentInterface> Components { get; }
    internal HashSet<string> ErrorEnums { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal CrateMap(IReadOnlyList<ComponentInterface> components, NamespaceConfig namespaces)
    {
        this.namespaces = namespaces;
        Components = components.Where(c => !c.IsEmpty).ToArray();
        for (int i = 0; i < Components.Count; i++)
        {
            var component = Components[i];
            string crate = BindingNames.NormalizeCrate(component.CrateName);
            crateNamespaces[crate] = namespaces.ResolveNamespace(component.CrateName, isRootCrate: i == 0);
            foreach (var type in TypeNames(component)) Register(symbolOwners, type, crate);
            foreach (var fn in component.Functions) Register(symbolOwners, fn.Name, crate);
            foreach (var error in component.Enums.Where(IsError))
            {
                ErrorEnums.Add(error.Name);
                ErrorEnums.Add(BindingNames.ToPascalCase(error.Name));
            }
        }
    }

    private static void Register(Dictionary<string, string> map, string name, string value)
    {
        map[name] = value;
        map[BindingNames.ToPascalCase(name)] = value;
    }

    private static bool IsError(EnumMetadata e) => e.Shape is EnumShape.ErrorFlat or EnumShape.ErrorComplex;

    internal static IEnumerable<string> TypeNames(ComponentInterface component, bool includeErrors = true)
    {
        foreach (var record in component.Records) yield return record.Name;
        foreach (var e in component.Enums)
            if (includeErrors || !IsError(e)) yield return e.Name;
        foreach (var obj in component.Objects) yield return obj.Name;
        foreach (var callback in component.CallbackInterfaces) yield return callback.Name;
    }

    internal IReadOnlyList<BoltFfiMetadataEnvelope> Route(IReadOnlyList<BoltFfiMetadataEnvelope> envelopes) =>
        Components.Count == 0 ? envelopes :
            BoltFfiCoexistence.Prepare(envelopes, Components.Select(c => c.CrateName), symbolOwners);

    internal bool IsRoot(string crate) => Components.Count == 0 ||
        string.Equals(BindingNames.NormalizeCrate(Components[0].CrateName), crate, StringComparison.OrdinalIgnoreCase);

    internal ComponentInterface? Find(string crate) =>
        Components.FirstOrDefault(c => string.Equals(BindingNames.NormalizeCrate(c.CrateName), crate, StringComparison.OrdinalIgnoreCase));

    internal string Resolve(string crate)
    {
        string key = BindingNames.NormalizeCrate(crate);
        return crateNamespaces.TryGetValue(key, out var ns) ? ns : namespaces.ResolveNamespace(key, false);
    }

    internal IEnumerable<string> Imports(string target)
    {
        static string Unqualify(string ns) => ns.StartsWith("global::") ? ns.Substring("global::".Length) : ns;
        string current = Unqualify(target);
        return crateNamespaces.Values.Where(ns => !string.IsNullOrWhiteSpace(ns)).Select(Unqualify)
            .Where(ns => !string.Equals(ns, current, StringComparison.OrdinalIgnoreCase)).Distinct();
    }

    internal IReadOnlyDictionary<string, string> TypeNamespaces(string target, IReadOnlyList<BoltFfiDecl> declarations)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in symbolOwners)
            if (crateNamespaces.TryGetValue(pair.Value, out var ns)) map[pair.Key] = ns;
        // A local BoltFFI declaration takes precedence over an imported name.
        foreach (var decl in declarations)
            if (!string.IsNullOrEmpty(decl.DeclName)) Register(map, decl.DeclName, target);
        return map;
    }
}
