using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace UniFFISharp.Tests;

public class IncrementalInputTests
{
    private const string Json = """
        {"magic":"boltffi.bindings","package":{"name":"clock"},"bindings":{"Native":{"decls":[]}}}
        """;

    private static Dictionary<string, string> Options(string engine, string ns) => new()
    {
        ["build_metadata.AdditionalFiles.UniFFI"] = "true",
        ["build_property.UniFFIEngine"] = engine,
        ["build_property.BoltFFINamespace"] = ns
    };

    [Fact]
    public void NamespaceEditsReuseMetadataButChangingEnginesInvalidatesIt()
    {
        using var lib = new BoltTestLibrary(Json);
        var compilation = CSharpCompilation.Create("Test");
        var driver = lib.CreateDriver(Options("Auto", "First"), trackSteps: true, stampSuffix: "|123");
        driver = driver.RunGenerators(compilation);
        Assert.Contains("namespace First", Bindings(driver));

        driver = driver.WithUpdatedAnalyzerConfigOptions(new BoltTestLibrary.OptionsProvider(Options("Auto", "Second")))
            .RunGenerators(compilation);
        Assert.Equal(IncrementalStepRunReason.Cached, ExtractionReason(driver));
        Assert.Contains("namespace Second", Bindings(driver));

        driver = driver.WithUpdatedAnalyzerConfigOptions(new BoltTestLibrary.OptionsProvider(Options("UniFFI", "Second")))
            .RunGenerators(compilation);
        Assert.Equal(IncrementalStepRunReason.Modified, ExtractionReason(driver));
        Assert.DoesNotContain(driver.GetRunResult().GeneratedTrees, tree => tree.FilePath.Contains("BoltFFIBindings"));

        static string Bindings(GeneratorDriver driver) =>
            driver.GetRunResult().Results.Single().GeneratedSources
                .Single(s => s.HintName == "BoltFFIBindings.clock.g.cs").SourceText.ToString();

        static IncrementalStepRunReason ExtractionReason(GeneratorDriver driver) =>
            driver.GetRunResult().Results.Single().TrackedSteps["UniFFI.LibraryMetadata"].Single().Outputs.Single().Reason;
    }

    [Fact]
    public void UnmarkedAdditionalFilesAreIgnored()
    {
        using var lib = new BoltTestLibrary(Json);
        var options = Options("Dual", "Other");
        options.Remove("build_metadata.AdditionalFiles.UniFFI");
        var result = lib.CreateDriver(options).RunGenerators(CSharpCompilation.Create("Test")).GetRunResult();
        Assert.Null(result.Results.Single().Exception);
        Assert.Equal("UniFFIPreferenceAttributes.g.cs", Assert.Single(result.Results.Single().GeneratedSources).HintName);
    }
}
