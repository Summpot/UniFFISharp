using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator;

/// <summary>Matches partial declarations and assigns ownership of managed methods.</summary>
internal sealed class MethodBindings(
    GeneratorSettings settings, UserSyntaxSnapshot users, Action<string, ArbitrationDecision> reportWarning)
{
    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    private static bool Matches(string declared, string target) =>
        string.IsNullOrEmpty(declared) || Names.Equals(declared, target);

    private static MethodEmissionConfig Configure(UserPartialMethodInfo? method, bool emit = true) => new()
    {
        EmitMethod = emit,
        IsPartial = emit && method != null,
        SuppressGCTransition = method?.SuppressGCTransition ?? false
    };

    private static IEnumerable<BoltFfiFunctionDecl> Functions(IReadOnlyList<BoltFfiDecl> declarations)
    {
        foreach (var decl in declarations)
            if (decl.Kind == BoltFfiDeclKind.Function && decl.Function != null)
                yield return decl.Function;
    }

    private Dictionary<string, UserPartialMethodInfo> FreeMethods(string owner, string ns)
    {
        var methods = new Dictionary<string, UserPartialMethodInfo>(Names);
        foreach (var m in users.PartialMethods)
        {
            if (!Names.Equals(m.ContainingTypeName, owner) || !Matches(m.ContainingNamespace, ns)) continue;
            methods[m.MethodName] = m;
            methods[BindingNames.WithAsyncSuffix(m.MethodName)] = m;
        }
        return methods;
    }

    private InteropEngine ClassPreference(string owner, string ns) =>
        users.TypePreferences.FirstOrDefault(t => Names.Equals(t.TypeName, owner) && Matches(t.ContainingNamespace, ns))
            ?.Engine ?? InteropEngine.Auto;

    private ArbitrationDecision Decide(string name, FnMetadata? uni, BoltFfiFunctionDecl? bolt, ComponentInterface? component,
        UserPartialMethodInfo? method, InteropEngine classPreference, bool shared)
    {
        // A global preference for the other engine does not silence a warning
        // for a single-engine crate. Explicit method and type preferences do.
        var preference = settings.PreferredEngine;
        if (!shared)
        {
            var available = uni == null ? InteropEngine.BoltFFI : InteropEngine.UniFFI;
            if (preference != available) preference = InteropEngine.Auto;
        }
        if (classPreference != InteropEngine.Auto) preference = classPreference;
        if (method != null && method.HasExplicitOverride && method.Engine != InteropEngine.Auto)
            preference = method.Engine;

        var decision = InteropArbitrator.Arbitrate(uni, bolt, preference, component);
        if ((settings.WarnSuboptimal ?? shared) && decision.IsSuboptimalMissingExport)
            reportWarning(name, decision);
        return decision;
    }

    internal Dictionary<string, MethodEmissionConfig>? ForUniFFI(string crate, string ns, ComponentInterface component) =>
        ForSingle(crate, ns, component, null);

    internal Dictionary<string, MethodEmissionConfig>? ForBoltFFI(string crate, string ns,
        IReadOnlyList<BoltFfiDecl> declarations, bool hasMatchingComponent) =>
        ForSingle(crate, ns, null, hasMatchingComponent ? null : declarations);

    private Dictionary<string, MethodEmissionConfig>? ForSingle(string crate, string ns,
        ComponentInterface? component, IReadOnlyList<BoltFfiDecl>? declarations)
    {
        string owner = BindingNames.MethodsClass(BindingNames.ToPascalCase(crate));
        Dictionary<string, MethodEmissionConfig>? configs = null;
        foreach (var m in users.PartialMethods)
        {
            if (!Matches(m.ContainingNamespace, ns)) continue;
            string key = Names.Equals(m.ContainingTypeName, owner) ? m.MethodName : $"{m.ContainingTypeName}.{m.MethodName}";
            configs ??= new Dictionary<string, MethodEmissionConfig>(Names);
            configs[key] = Configure(m);
        }

        if (settings.WarnSuboptimal != true || (component == null && declarations == null)) return configs;
        var methods = FreeMethods(owner, ns);
        var preference = ClassPreference(owner, ns);
        if (component != null)
        {
            foreach (var fn in component.Functions)
            {
                string name = BindingNames.ToPascalCase(fn.Name);
                var method = BindingNames.FindFunction(methods, name, fn.IsAsync);
                Decide(name, fn, null, component, method, preference, shared: false);
            }
        }
        if (declarations != null)
        {
            foreach (var fn in Functions(declarations))
            {
                string name = fn.Name.ToPascalCase();
                var method = BindingNames.FindFunction(methods, name, fn.IsAsync);
                Decide(name, null, fn, null, method, preference, shared: false);
            }
        }
        return configs;
    }

    internal (Dictionary<string, MethodEmissionConfig> UniFFI, Dictionary<string, MethodEmissionConfig> BoltFFI)
        ForSharedNamespace(string crate, string ns, ComponentInterface component, IReadOnlyList<BoltFfiDecl> declarations)
    {
        string owner = BindingNames.MethodsClass(BindingNames.ToPascalCase(crate));
        var preference = ClassPreference(owner, ns);
        var methods = FreeMethods(owner, ns);
        var names = new HashSet<string>(Names);
        var uniFunctions = new Dictionary<string, FnMetadata>(Names);
        var boltFunctions = new Dictionary<string, BoltFfiFunctionDecl>(Names);

        void Index<T>(Dictionary<string, T> index, T fn, string raw, string pascal, bool async)
        {
            // Raw aliases participate in lookup only, never in diagnostic enumeration.
            names.Add(pascal);
            index[pascal] = index[raw] = fn;
            string managed = BindingNames.WithAsyncSuffix(pascal, async);
            if (managed == pascal) return;
            names.Add(managed);
            index[managed] = fn;
        }

        foreach (var fn in component.Functions)
            Index(uniFunctions, fn, fn.Name, BindingNames.ToPascalCase(fn.Name), fn.IsAsync);
        foreach (var fn in Functions(declarations))
            Index(boltFunctions, fn, fn.Name.ToSnakeCase(), fn.Name.ToPascalCase(), fn.IsAsync);

        var uni = new Dictionary<string, MethodEmissionConfig>(Names);
        var bolt = new Dictionary<string, MethodEmissionConfig>(Names);
        foreach (var name in names)
        {
            uniFunctions.TryGetValue(name, out var uniFn);
            boltFunctions.TryGetValue(name, out var boltFn);
            // A mixed sync/async pair can also expose a distinct synchronous
            // method. Do not apply an Async declaration to its bare name.
            bool asyncOnly = uniFn?.IsAsync != false && boltFn?.IsAsync != false;
            var method = BindingNames.FindFunction(methods, name, asyncOnly);
            var decision = Decide(name, uniFn, boltFn, component, method, preference, shared: true);
            bool selectUni = decision.SelectedEngine == InteropEngine.UniFFI;
            uni[name] = Configure(method, selectUni);
            bolt[name] = Configure(method, !selectUni);
        }

        // Object methods retain their existing type-qualified keys on both engines.
        foreach (var m in users.PartialMethods)
        {
            if (Names.Equals(m.ContainingTypeName, owner)) continue;
            string key = $"{m.ContainingTypeName}.{m.MethodName}";
            uni[key] = Configure(m);
            bolt[key] = Configure(m);
        }
        return (uni, bolt);
    }
}
