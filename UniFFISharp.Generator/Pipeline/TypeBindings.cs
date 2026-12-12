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
    internal (IReadOnlyList<BoltFfiDecl> BoltFFI, HashSet<string>? SuppressUniFFI) ForSharedNamespace(
        string crate, string ns, ComponentInterface component, IReadOnlyList<BoltFfiDecl> declarations,
        HashSet<string> errorEnums)
    {
        if (settings.ReportCollisions)
        {
            var uni = new HashSet<string>(CrateMap.TypeNames(component), Names);
            var bolt = DeclaredNames(declarations);
            bolt.Add(BindingNames.MethodsClass(BindingNames.ToPascalCase(crate)));
            foreach (var name in bolt)
                if (uni.Contains(name)) reportCollision(name, ns);
            return (declarations, null);
        }

        if (settings.PreferredEngine == InteropEngine.UniFFI)
        {
            var owned = new HashSet<string>(CrateMap.TypeNames(component, includeErrors: false), Names);
            if (owned.Count != 0)
                declarations = declarations.Where(Keep).ToList();
            return (declarations, null);

            bool Keep(BoltFfiDecl decl)
            {
                string name = decl.DeclName;
                if (!owned.Contains(name)) return true;
                if (IsType(decl)) return false;

                // Members live on the methods class. Restore an unrelated member
                // without reintroducing a previously suppressed duplicate export.
                string member = BindingNames.WithAsyncSuffix(name, decl.Function?.IsAsync == true);
                return !component.Functions.Any(f => Names.Equals(BindingNames.UniFfiMethod(f.Name, f.IsAsync), member));
            }
        }

        // UniFFI owns one-based flat enums and the exception hierarchy. Keep BoltFFI
        // decoders for errors and its tagged union declarations for data enums.
        var flat = new HashSet<string>(component.Enums.Where(e => e.IsFlat).Select(e => e.Name), Names);
        if (flat.Count != 0)
            declarations = declarations.Where(d => d.Kind != BoltFfiDeclKind.Enum || !flat.Contains(d.DeclName)).ToList();
        var suppress = DeclaredNames(declarations.Where(IsType));
        suppress.ExceptWith(errorEnums);
        return (declarations, suppress);
    }
}
