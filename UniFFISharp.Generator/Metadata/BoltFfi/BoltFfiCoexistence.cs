using System;
using System.Collections.Generic;
using System.Linq;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

/// <summary>Routes aggregate BoltFFI exports to their UniFFI component namespaces.</summary>
internal static class BoltFfiCoexistence
{
    internal static IReadOnlyList<BoltFfiMetadataEnvelope> Prepare(
        IReadOnlyList<BoltFfiMetadataEnvelope> envelopes,
        IEnumerable<string> crateNames,
        IReadOnlyDictionary<string, string>? typeToCrate = null)
    {
        var crates = crateNames.Select(BindingNames.NormalizeCrate).OrderByDescending(n => n.Length).ToArray();
        var groups = new Dictionary<string, BoltFfiMetadataEnvelope>(StringComparer.OrdinalIgnoreCase);
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        foreach (var envelope in envelopes)
        {
            if (envelope.Bindings.Native is not { } native) continue;
            ILookup<string, BoltFfiCanonicalName>? classes = null;
            foreach (var decl in native.Decls)
            {
                if (decl.Function is { } fn && !CanBind(fn)) continue;
                var (canonName, symbol) = Export(decl);
                string? routingSymbol = symbol;
                if (decl.Stream?.Owner is { } receiver)
                {
                    // Use the same name and prefix as the class, even when it
                    // appears later. Deduplicate using the stream's own export.
                    classes ??= native.Decls.Where(d => d.Class != null)
                        .Select(d => d.Class!.Name).ToLookup(name => name.ToPascalCase());
                    canonName = classes[receiver.CustomTypeName].LastOrDefault();
                    routingSymbol = canonName?.ToSnakeCase() ?? symbol;
                }

                string? crate = null;
                if (canonName != null && typeToCrate != null && (
                    typeToCrate.TryGetValue(canonName.ToPascalCase(), out var mc) ||
                    typeToCrate.TryGetValue(canonName.ToSnakeCase(), out mc) ||
                    (!string.IsNullOrEmpty(canonName.SourceSpelling) && typeToCrate.TryGetValue(canonName.SourceSpelling!, out mc))))
                {
                    crate = mc;
                }
                if (crate == null && routingSymbol != null)
                {
                    crate = crates.FirstOrDefault(n =>
                        routingSymbol.StartsWith("boltffi_function_" + n + "_", StringComparison.Ordinal) ||
                        routingSymbol.StartsWith("boltffi_callback_" + n + "_", StringComparison.Ordinal) ||
                        routingSymbol.StartsWith("boltffi_stream_" + n + "_", StringComparison.Ordinal) ||
                        routingSymbol.StartsWith("boltffi_constant_" + n + "_", StringComparison.Ordinal) ||
                        routingSymbol.StartsWith("boltffi_class_" + n + "_", StringComparison.Ordinal) ||
                        routingSymbol.StartsWith(n + "_", StringComparison.Ordinal));
                }
                crate ??= envelope.Package.PackageName;
                crate = BindingNames.NormalizeCrate(crate);

                if (symbol != null && !symbols.Add($"{crate}::{symbol}")) continue;

                if (!groups.TryGetValue(crate, out var group))
                {
                    var package = new BoltFfiPackageInfo { Version = envelope.Package.Version };
                    package.Name.Parts.Add(crate);
                    group = new BoltFfiMetadataEnvelope
                    {
                        Magic = envelope.Magic,
                        Format = envelope.Format,
                        Surface = envelope.Surface,
                        Package = package,
                        Bindings = new BoltFfiSerializedBindings
                        {
                            Native = new BoltFfiNativeBindings { Package = package }
                        }
                    };
                    groups.Add(crate, group);
                }
                group.Bindings.Native!.Decls.Add(decl);
            }
        }
        return groups.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Value).ToArray();
    }

    private static (BoltFfiCanonicalName? Name, string? Symbol) Export(BoltFfiDecl decl)
    {
        if (decl.Function is { } fn) return (fn.Name, fn.Symbol);
        if (decl.Callback is { } cb) return (cb.Name, cb.RegisterSymbol ?? cb.Name.ToSnakeCase());
        if (decl.Stream is { } stream) return (stream.Name, stream.SubscribeSymbol ?? stream.Name.ToSnakeCase());
        var name = decl.Constant?.Name ?? decl.Record?.Name ?? decl.Enum?.Name ?? decl.Class?.Name;
        return (name, name?.ToSnakeCase());
    }

    internal static bool CanBind(BoltFfiFunctionDecl function) =>
        !string.IsNullOrEmpty(function.Symbol) &&
        function.ReturnType != null &&
        BoltFfiSignature.HasSupportedTypes(function);
}
