using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator;

/// <summary>Assigns declarations when both engines target the same namespace.</summary>
internal sealed class TypeBindings(GeneratorSettings settings, Action<string, string> reportCollision)
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    private static bool IsType(BoltFfiDecl decl) => decl.Kind is
        BoltFfiDeclKind.Record or BoltFfiDeclKind.Enum or BoltFfiDeclKind.Class or BoltFfiDeclKind.Callback;

    private static HashSet<string> DeclaredNames(IEnumerable<BoltFfiDecl> declarations) =>
        new(declarations.Select(d => d.DeclName).Where(name => !string.IsNullOrEmpty(name)), Names);

    // A null suppression set leaves the engines' method bindings independent.
    // Filter into a new list only when needed. Input envelopes can be reused.
    internal (IReadOnlyList<BoltFfiDecl> BoltFFI, HashSet<string>? SuppressUniFFI,
        IReadOnlyDictionary<string, BoltFfiDecl>? SharedData) ForSharedNamespace(
        string crate, string ns, ComponentInterface component, IReadOnlyList<BoltFfiDecl> declarations,
        HashSet<string> errorEnums, bool sameDeclarationNamespace)
    {
        if (!settings.ReportCollisions && settings.PreferredEngine != InteropEngine.UniFFI)
        {
            var (bolt, suppress) = PreferBoltTypes(component, declarations, errorEnums);
            return (bolt, suppress, null);
        }

        // Preserve legacy metadata matches. Only a type with the exact same
        // emitted C# name and namespace can create an additional collision.
        var raw = new HashSet<string>(CrateMap.TypeNames(component, includeErrors: settings.ReportCollisions), Names);
        var managed = sameDeclarationNamespace
            ? new HashSet<string>(raw.Select(BindingNames.ToPascalCase), StringComparer.Ordinal)
            : null;
        bool Matches(string name, bool isType) => raw.Contains(name) || (isType && managed?.Contains(name) == true);

        if (settings.ReportCollisions)
        {
            var seen = new HashSet<string>(Names);
            foreach (var decl in declarations) Report(decl.DeclName, IsType(decl));
            Report(BindingNames.MethodsClass(BindingNames.ToPascalCase(crate)), true);
            return (declarations, null, null);

            void Report(string name, bool isType)
            {
                if (name.Length != 0 && Matches(name, isType) && seen.Add(name)) reportCollision(name, ns);
            }
        }

        var data = new HashSet<(BoltFfiDeclKind, string)>();
        foreach (var record in component.Records)
            data.Add((BoltFfiDeclKind.Record, BindingNames.ToPascalCase(record.Name)));
        foreach (var en in component.Enums)
            if (!en.IsError && !en.IsFlat)
                data.Add((BoltFfiDeclKind.Enum, BindingNames.ToPascalCase(en.Name)));

        Dictionary<string, BoltFfiDecl>? shared = null;
        if (raw.Count != 0)
            declarations = declarations.Where(Keep).ToList();
        return (declarations, null, shared);

        bool Keep(BoltFfiDecl decl)
        {
            string name = decl.DeclName;
            bool isType = IsType(decl);
            if (!Matches(name, isType)) return true;
            if (isType)
            {
                // A BoltFFI buffer can still contain the shared type, including
                // a direct record nested inside a field or a list.
                if (data.Contains((decl.Kind, name)) &&
                    (decl.Record != null || decl.Enum is { IsCStyle: false, IsError: false }))
                    (shared ??= new(StringComparer.Ordinal))[name] = decl;
                return false;
            }

            // Members live on the methods class. Restore an unrelated member
            // without reintroducing a previously suppressed duplicate export.
            string member = BindingNames.WithAsyncSuffix(name, decl.Function?.IsAsync == true);
            return !component.Functions.Any(f => Names.Equals(BindingNames.UniFfiMethod(f.Name, f.IsAsync), member));
        }
    }

    private static (IReadOnlyList<BoltFfiDecl>, HashSet<string>) PreferBoltTypes(
        ComponentInterface component, IReadOnlyList<BoltFfiDecl> declarations, HashSet<string> errorEnums)
    {
        // Match flat enums by metadata name. For a managed-only match, existing
        // consumers rely on BoltFFI discriminants. UniFFI still converts its own
        // one-based wire tags. Error decoders extend the UniFFI hierarchy.
        var flat = new HashSet<string>(component.Enums.Where(e => e.IsFlat).Select(e => e.Name), Names);
        if (flat.Count != 0)
            declarations = declarations.Where(d => d.Kind != BoltFfiDeclKind.Enum || !flat.Contains(d.DeclName)).ToList();
        var suppress = DeclaredNames(declarations.Where(IsType));
        suppress.ExceptWith(errorEnums);
        return (declarations, suppress);
    }
}
