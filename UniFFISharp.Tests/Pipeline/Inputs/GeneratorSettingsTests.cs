using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Arbitration;
using Xunit;

namespace UniFFISharp.Tests;

public class GeneratorSettingsTests
{
    private sealed class MissingOptions : AnalyzerConfigOptions
    {
        public HashSet<string> Requested { get; } = new();

        public override bool TryGetValue(string key, out string value)
        {
            Requested.Add(key);
            value = "";
            return false;
        }
    }

    [Fact]
    public void BuildPropsExposeEveryGeneratorSetting()
    {
        var missing = new MissingOptions();
        _ = new GeneratorSettings(missing);
        using var stream = typeof(GeneratorSettingsTests).Assembly.GetManifestResourceStream("UniFFISharp.props");
        var exposed = XDocument.Load(stream!).Descendants("CompilerVisibleProperty")
            .Select(p => "build_property." + (string?)p.Attribute("Include"));
        Assert.NotEmpty(missing.Requested);
        Assert.Equal(missing.Requested.Order(), exposed.Order());
    }

    private static GeneratorSettings Read(Dictionary<string, string> values) =>
        new(new BoltTestLibrary.OptionsProvider(values).GlobalOptions);

    [Fact]
    public void DefaultsAndInvalidFlagsKeepAutomaticBehavior()
    {
        var settings = Read(new());
        Assert.Equal(InteropEngine.Auto, settings.Engine);
        Assert.Equal(InteropEngine.Auto, settings.PreferredEngine);
        Assert.False(settings.ReportCollisions);
        Assert.Null(settings.UseNativeUnions);
        Assert.Null(settings.WarnSuboptimal);
        Assert.False(settings.SkipChecksums);
        Assert.Equal(settings, Read(new()
        {
            ["build_property.UniFFIEngine"] = "Dual",
            ["build_property.UniFFIEnginePrefer"] = "unknown",
            ["build_property.UniFFIWarnSuboptimalEngine"] = "?",
            ["build_property.UniFFIUseNativeUnions"] = "  ",
            ["build_property.UniFFISkipChecksums"] = "1"
        }));
        Assert.NotEqual(settings, Read(new() { ["build_property.UniFFIEnginePrefer"] = "error" }));
    }

    [Fact]
    public void EncodedNamespacesAndExplicitFlagsTakePrecedence()
    {
        var settings = Read(new()
        {
            ["build_property._UniFFINamespaceEncoded"] = " Root%3Bsub%3DChild ",
            ["build_property.UniFFINamespace"] = "Truncated",
            ["build_property._BoltFFINamespaceEncoded"] = " ",
            ["build_property.BoltFFINamespace"] = " Separate ",
            ["build_property.UniFFIEngine"] = " UNIFFI ",
            ["build_property.UniFFIEnginePrefer"] = "preferBoltFFI",
            ["build_property.UniFFIUseNativeUnions"] = " false ",
            ["build_property.UniFFIWarnSuboptimalEngine"] = "TRUE",
            ["build_property.UniFFISkipChecksums"] = "true"
        });
        Assert.Equal("Root.Child", new NamespaceConfig(settings.Namespace).ResolveNamespace("sub", false));
        Assert.Equal("Separate", settings.BoltNamespace);
        Assert.Equal(InteropEngine.UniFFI, settings.Engine);
        Assert.Equal(InteropEngine.BoltFFI, settings.PreferredEngine);
        Assert.True(settings.WarnSuboptimal);
        var options = settings.CreateOptions(LanguageVersion.Preview);
        Assert.False(options.EffectiveUseNativeUnions);
        Assert.True(options.SkipChecksums);
    }
}
