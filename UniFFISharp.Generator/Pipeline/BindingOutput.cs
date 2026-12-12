using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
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
    private readonly TypeBindings types;
    private readonly CodeGeneratorOptions options;
    private readonly NamespaceConfig namespaces;
    private readonly NamespaceConfig boltNamespaces;
    private readonly UserSyntaxSnapshot users;
    private readonly MethodBindings methods;
    private readonly Action<string, string> addSource;

    internal BindingOutput(GeneratorSettings settings, LanguageVersion version, UserSyntaxSnapshot users,
        Action<string, string> addSource, Action<Diagnostic> report)
    {
        this.users = users;
        this.addSource = addSource;
        options = settings.CreateOptions(version);
        namespaces = new NamespaceConfig(settings.Namespace);
        boltNamespaces = settings.BoltNamespace.Length == 0 ? namespaces : new NamespaceConfig(settings.BoltNamespace);
        types = new TypeBindings(settings, (name, ns) => report(Diagnostic.Create(
            SymbolCollisionDescriptor, Location.None, name, ns)));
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
            IReadOnlyList<BoltFfiDecl> declarations = envelope.Bindings.Native.Decls;
            IReadOnlyDictionary<string, BoltFfiRecordDecl>? sharedRecords = null;
            Dictionary<string, MethodEmissionConfig>? configs = null;
            string ns = crates.Resolve(crate);
            if (component != null && Names.Equals(ns, target))
            {
                (declarations, var suppress, sharedRecords) = types.ForSharedNamespace(crate, ns, component, declarations,
                    crates.ErrorEnums, sameDeclarationNamespace: target == crates.ResolveReference(crate));
                if (suppress != null)
                {
                    var uni = options.Clone();
                    uni.SuppressTypeDefinitions = suppress;
                    uni.SuppressedTypeNamespace = target;
                    (uni.MethodConfigs, configs) = methods.ForSharedNamespace(crate, ns, component, declarations);
                    paired[crate] = uni;
                }
            }
            configs ??= methods.ForBoltFFI(crate, target, declarations, component != null);

            if (!generatedBoltFFI.Add(crate)) continue;
            var emitter = new BoltFfiEmitter(target, crates.TypeNamespaces(target, declarations),
                options.EffectiveUseNativeUnions, callbacks, crates.ErrorEnums,
                decls: declarations, definitions: declarations, sharedRecords: sharedRecords);
            string source = emitter.Generate(envelope.Package, fileName, configs, crates.Imports(target));
            if (!string.IsNullOrEmpty(source)) addSource($"BoltFFIBindings.{crate}.g.cs", source);
        }

        foreach (var component in crates.Components)
        {
            string crate = BindingNames.NormalizeCrate(component.CrateName);
            if (!generatedUniFFI.Add(crate)) continue;
            string ns = crates.Resolve(crate);
            var uni = paired.TryGetValue(crate, out var shared) ? shared : options.Clone();
            uni.ResolvedNamespace = ns;
            uni.MethodConfigs ??= methods.ForUniFFI(crate, crates.ResolveReference(crate), component);
            string source = CodeGenerator.Generate(component, fileName, crates.ResolveReference, uni, callbacks);
            addSource($"UniFFIBindings.{crate}.g.cs", source);
        }
    }
}
