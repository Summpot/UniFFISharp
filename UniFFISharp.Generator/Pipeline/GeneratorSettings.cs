using System;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;

namespace UniFFISharp.Generator;

/// <summary>Normalized, value-comparable MSBuild inputs for the incremental pipeline.</summary>
internal sealed record GeneratorSettings
{
    internal string Namespace { get; }
    internal string BoltNamespace { get; }
    internal InteropEngine Engine { get; }
    internal InteropEngine PreferredEngine { get; }
    internal bool ReportCollisions { get; }
    internal bool? UseNativeUnions { get; }
    internal bool? WarnSuboptimal { get; }
    internal bool SkipChecksums { get; }

    internal GeneratorSettings(AnalyzerConfigOptions options)
    {
        string? Read(string key) =>
            options.TryGetValue("build_property." + key, out var text) && !string.IsNullOrWhiteSpace(text)
                ? text.Trim() : null;
        bool? Flag(string key) => bool.TryParse(Read(key), out bool value) ? value : null;
        static InteropEngine Select(string? value, string prefix = "")
        {
            if (string.Equals(value, prefix + "UniFFI", StringComparison.OrdinalIgnoreCase)) return InteropEngine.UniFFI;
            if (string.Equals(value, prefix + "BoltFFI", StringComparison.OrdinalIgnoreCase)) return InteropEngine.BoltFFI;
            return InteropEngine.Auto;
        }

        Namespace = Read("_UniFFINamespaceEncoded") ?? Read("UniFFINamespace") ?? "";
        BoltNamespace = Read("_BoltFFINamespaceEncoded") ?? Read("BoltFFINamespace") ?? "";
        // Auto, Dual and unrecognized modes all inspect both kinds of metadata.
        Engine = Select(Read("UniFFIEngine"));
        var prefer = Read("UniFFIEnginePrefer");
        PreferredEngine = Select(prefer, "Prefer");
        ReportCollisions = string.Equals(prefer, "Error", StringComparison.OrdinalIgnoreCase);
        UseNativeUnions = Flag("UniFFIUseNativeUnions");
        WarnSuboptimal = Flag("UniFFIWarnSuboptimalEngine");
        SkipChecksums = Flag("UniFFISkipChecksums") ?? false;
    }

    internal CodeGeneratorOptions CreateOptions(LanguageVersion languageVersion) => new()
    {
        LanguageVersion = languageVersion,
        HasUnionAttributeSupport = (int)languageVersion >= 1500 || languageVersion == LanguageVersion.Preview,
        UseNativeUnions = UseNativeUnions,
        SkipChecksums = SkipChecksums
    };
}
