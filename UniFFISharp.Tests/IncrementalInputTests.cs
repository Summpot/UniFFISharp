using System.Collections.Generic;
using System.IO;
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

    [Fact]
    public void AnAdjacentArchiveCanChangeWithoutChangingTheInputStamp()
    {
        using var library = new BoltTestLibrary(Json);
        var compilation = CSharpCompilation.Create("Test");
        var options = Options("UniFFI", "Demo");
        var driver = library.CreateDriver(options, stampSuffix: "|123").RunGenerators(compilation);
        Assert.DoesNotContain(driver.GetRunResult().GeneratedTrees, tree => tree.FilePath.Contains("UniFFIBindings.demo"));

        string path = Path.ChangeExtension(library.LibraryPath, ".a");
        var obj = NativeObjectFixture.Coff(NativeObjectFixture.UniRecord("Added"), "UNIFFI_META_ADDED");
        File.WriteAllBytes(path, NativeObjectFixture.Archive(("record.obj", obj)));
        driver = Rerun(driver, ".a=42");
        Assert.Contains(driver.GetRunResult().GeneratedTrees, tree => tree.ToString().Contains("record struct Added"));

        File.Delete(path);
        driver = Rerun(driver, "");
        Assert.DoesNotContain(driver.GetRunResult().GeneratedTrees, tree => tree.FilePath.Contains("UniFFIBindings.demo"));

        GeneratorDriver Rerun(GeneratorDriver previous, string version) =>
            previous.WithUpdatedAnalyzerConfigOptions(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>(options)
            {
                ["build_metadata.AdditionalFiles.UniFFISidecars"] = version
            })).RunGenerators(compilation);
    }
}
