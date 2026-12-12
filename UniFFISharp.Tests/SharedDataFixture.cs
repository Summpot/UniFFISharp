using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

internal static class SharedDataFixture
{
    internal static (string Uni, string Bolt) Generate(ComponentInterface component, BoltFfiMetadataEnvelope envelope,
        string ns, string preference)
    {
        string crate = component.CrateName;
        var input = new ExtractedLibraryMetadata(crate, crate + ".dll", [component], [envelope]);
        var settings = new GeneratorSettings(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFINamespace"] = ns,
            ["build_property.UniFFIEnginePrefer"] = preference
        }).GlobalOptions);
        var sources = new Dictionary<string, string>();
        var output = new BindingOutput(settings, LanguageVersion.Default, UserSyntaxSnapshot.Empty,
            sources.Add, diagnostic => Assert.Fail(diagnostic.ToString()));
        output.Emit([input]);

        return (sources[$"UniFFIBindings.{crate}.g.cs"], sources[$"BoltFFIBindings.{crate}.g.cs"]);
    }
}
