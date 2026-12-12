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
            if (envelope.Bindings.Native == null) continue;
            foreach (var decl in envelope.Bindings.Native.Decls)
            {
                string? symbol = null;
                BoltFfiCanonicalName? canonName = null;
                if (decl.Function != null)
                {
                    if (!CanBind(decl.Function)) continue;
                    symbol = decl.Function.Symbol;
                    canonName = decl.Function.Name;
                }
                else if (decl.Callback != null)
                {
                    symbol = decl.Callback.RegisterSymbol ?? decl.Callback.Name.ToSnakeCase();
                    canonName = decl.Callback.Name;
                }
                else if (decl.Stream != null)
                {
                    symbol = decl.Stream.SubscribeSymbol ?? decl.Stream.Name.ToSnakeCase();
                    canonName = decl.Stream.Name;
                }
                else if (decl.Constant != null)
                {
                    symbol = decl.Constant.Name.ToSnakeCase();
                    canonName = decl.Constant.Name;
                }
                else if (decl.Record != null)
                {
                    symbol = decl.Record.Name.ToSnakeCase();
                    canonName = decl.Record.Name;
                }
                else if (decl.Enum != null)
                {
                    symbol = decl.Enum.Name.ToSnakeCase();
                    canonName = decl.Enum.Name;
                }
                else if (decl.Class != null)
                {
                    symbol = decl.Class.Name.ToSnakeCase();
                    canonName = decl.Class.Name;
                }

                string? crate = null;
                if (canonName != null && typeToCrate != null && (
                    typeToCrate.TryGetValue(canonName.ToPascalCase(), out var mc) ||
                    typeToCrate.TryGetValue(canonName.ToSnakeCase(), out mc) ||
                    (!string.IsNullOrEmpty(canonName.SourceSpelling) && typeToCrate.TryGetValue(canonName.SourceSpelling!, out mc))))
                {
                    crate = mc;
                }
                if (crate == null && symbol != null)
                {
                    crate = crates.FirstOrDefault(n =>
                        symbol.StartsWith("boltffi_function_" + n + "_", StringComparison.Ordinal) ||
                        symbol.StartsWith("boltffi_callback_" + n + "_", StringComparison.Ordinal) ||
                        symbol.StartsWith("boltffi_stream_" + n + "_", StringComparison.Ordinal) ||
                        symbol.StartsWith("boltffi_constant_" + n + "_", StringComparison.Ordinal) ||
                        symbol.StartsWith("boltffi_class_" + n + "_", StringComparison.Ordinal) ||
                        symbol.StartsWith(n + "_", StringComparison.Ordinal));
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

    internal static bool CanBind(BoltFfiFunctionDecl function) =>
        !string.IsNullOrEmpty(function.Symbol) &&
        function.ReturnType != null &&
        BoltFfiSignature.HasSupportedTypes(function);
}
