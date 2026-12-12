using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator;

/// <summary>Owns hint deduplication and emission for one Roslyn output invocation.</summary>
internal sealed class BindingOutput
{
    private static readonly DiagnosticDescriptor SymbolCollisionDescriptor = new(
        "UFFI0020",
        "Symbol collision between UniFFI and BoltFFI",
        "Symbol '{0}' is exported by both UniFFI and BoltFFI in namespace '{1}'. Configure <UniFFIEnginePrefer> to choose one or <BoltFFINamespace> to redirect.",
        "UniFFISharp",
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    private static readonly DiagnosticDescriptor SuboptimalEngineDescriptor = new(
        "UFFI0021",
        "Suboptimal FFI engine binding in Auto mode",
        "Method '{0}' is using {1}, but would achieve significantly better performance with {2} ({3}). Export it via #[{4}::export] in Rust to enable the faster path.",
        "UniFFISharp",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
    private readonly HashSet<string> generatedUniFFI = new(Names);
    private readonly HashSet<string> generatedBoltFFI = new(Names);
    private readonly GeneratorSettings settings;
    private readonly CodeGeneratorOptions options;
    private readonly NamespaceConfig namespaces;
    private readonly NamespaceConfig boltNamespaces;
    private readonly UserSyntaxSnapshot users;
    private readonly MethodBindings methods;
    private readonly Action<string, string> addSource;
    private readonly Action<Diagnostic> report;

    internal BindingOutput(GeneratorSettings settings, LanguageVersion version, UserSyntaxSnapshot users,
        Action<string, string> addSource, Action<Diagnostic> report)
    {
        this.settings = settings;
        this.users = users;
        this.addSource = addSource;
        this.report = report;
        options = settings.CreateOptions(version);
        namespaces = new NamespaceConfig(settings.Namespace);
        boltNamespaces = settings.BoltNamespace.Length == 0 ? namespaces : new NamespaceConfig(settings.BoltNamespace);
        methods = new MethodBindings(settings, users, (name, decision) => report(Diagnostic.Create(
            SuboptimalEngineDescriptor, Location.None, name, decision.SelectedEngine,
            decision.OptimalEngine, decision.PerformanceReason, decision.MissingMacro)));
    }

    internal void Emit(IReadOnlyList<ExtractedLibraryMetadata> libraries)
    {
        var callbacks = CallbackTargets.Select(users.CallbackImplementations, libraries);
        foreach (var library in libraries) EmitLibrary(library, callbacks);
    }

    private void EmitLibrary(ExtractedLibraryMetadata library, IReadOnlyList<CallbackImplementationInfo> callbacks)
    {
        string fileName = Path.GetFileName(library.LibraryPath);
        var crates = new CrateMap(library.ComponentInterfaces, namespaces);
        var paired = new Dictionary<string, CodeGeneratorOptions>(Names);
        foreach (var envelope in crates.Route(library.BoltEnvelopes))
        {
            if (envelope.Bindings.Native == null) continue;
            string crate = BindingNames.NormalizeCrate(envelope.Package.PackageName);
            string target = boltNamespaces.ResolveNamespace(crate, crates.IsRoot(crate));
            var component = crates.Find(crate);
            // Only filter this invocation's copy. Envelopes can be reused after settings change.
            var declarations = new List<BoltFfiDecl>(envelope.Bindings.Native.Decls);
            Dictionary<string, MethodEmissionConfig>? configs = null;
            string ns = crates.Resolve(crate);
            if (component != null && Names.Equals(ns, target) && PlanSharedTypes(crate, ns, component, declarations))
            {
                var uni = options.Clone();
                (uni.MethodConfigs, configs) = methods.ForSharedNamespace(crate, ns, component, declarations);
                uni.SuppressTypeDefinitions = DeclaredNames(declarations);
                uni.SuppressTypeDefinitions.ExceptWith(crates.ErrorEnums);
                paired[crate] = uni;
            }
            configs ??= methods.ForBoltFFI(crate, target, declarations, component != null);

            if (!generatedBoltFFI.Add(crate)) continue;
            string source = BoltFfiCodeGenerator.Generate(envelope, fileName, target, configs,
                additionalUsings: crates.Imports(target),
                typeToNamespace: crates.TypeNamespaces(target, declarations),
                options: options,
                callbackImplementations: callbacks,
                uniffiDefinedErrorEnums: crates.ErrorEnums,
                declsOverride: declarations);
            if (!string.IsNullOrEmpty(source)) addSource($"BoltFFIBindings.{crate}.g.cs", source);
        }

        foreach (var component in crates.Components)
        {
            string crate = BindingNames.NormalizeCrate(component.CrateName);
            if (!generatedUniFFI.Add(crate)) continue;
            string ns = crates.Resolve(crate);
            var uni = paired.TryGetValue(crate, out var shared) ? shared : options.Clone();
            uni.ResolvedNamespace = ns;
            uni.MethodConfigs ??= methods.ForUniFFI(crate, BindingNames.ToPascalCase(ns), component);
            string source = CodeGenerator.Generate(component, fileName, crates.Resolve, uni, callbacks);
            addSource($"UniFFIBindings.{crate}.g.cs", source);
        }
    }

    private static HashSet<string> DeclaredNames(IEnumerable<BoltFfiDecl> declarations) =>
        new(declarations.Select(d => d.DeclName).Where(name => !string.IsNullOrEmpty(name)), Names);

    // Error and PreferUniFFI historically use each engine's individual method bindings.
    // Only the shared path assigns methods and suppresses UniFFI type declarations.
    private bool PlanSharedTypes(string crate, string ns, ComponentInterface component, List<BoltFfiDecl> declarations)
    {
        if (settings.ReportCollisions)
        {
            var uni = new HashSet<string>(CrateMap.TypeNames(component), Names);
            var bolt = DeclaredNames(declarations);
            bolt.Add(BindingNames.MethodsClass(BindingNames.ToPascalCase(crate)));
            foreach (var name in bolt)
                if (uni.Contains(name))
                    report(Diagnostic.Create(SymbolCollisionDescriptor, Location.None, name, ns));
            return false;
        }

        if (settings.PreferredEngine == InteropEngine.UniFFI)
        {
            var owned = new HashSet<string>(CrateMap.TypeNames(component, includeErrors: false), Names);
            declarations.RemoveAll(d => owned.Contains(d.DeclName));
            return false;
        }

        // UniFFI owns one-based flat enums and the exception hierarchy. Keep BoltFFI
        // decoders for errors and its tagged union declarations for data enums.
        var flat = new HashSet<string>(component.Enums
            .Where(e => e.IsFlat)
            .Select(e => e.Name), Names);
        declarations.RemoveAll(d => d.Kind == BoltFfiDeclKind.Enum && flat.Contains(d.DeclName));
        return true;
    }
}
