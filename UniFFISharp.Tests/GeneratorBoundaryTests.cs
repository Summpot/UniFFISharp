using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.BoltFfi;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class GeneratorBoundaryTests
{
    [Fact]
    public void UniFfiMetadataCompilesIndependently() => Compile(typeof(MetadataReader), "UniFFI");

    [Fact]
    public void BoltFfiMetadataCompilesIndependently() => Compile(typeof(BoltFfiMetadataEnvelope), "BoltFFI");

    [Fact]
    public void EngineSelectionNeedsOnlyMetadataAndNamingRules() =>
        Compile(typeof(InteropArbitrator), "UniFFI", "BoltFFI", "Arbitration");

    [Fact]
    public void UniFfiEmitterNeedsOnlyItsOwnMetadataAndSharedContracts() =>
        Compile(typeof(CodeGenerator), "UniFFI", "Arbitration.Models", "Codegen", "UniFFIEmitter");

    [Fact]
    public void BoltFfiEmitterNeedsOnlyItsOwnMetadataAndSharedContracts() =>
        Compile(typeof(BoltFfiCodeGenerator), "BoltFFI", "Arbitration.Models", "Codegen", "BoltFFIEmitter");

    private static void Compile(Type entry, params string[] layers)
    {
        var tests = typeof(GeneratorBoundaryTests).Assembly;
        var files = tests.GetManifestResourceNames();
        var sources = layers.Prepend("Shared").SelectMany(layer =>
        {
            var group = files.Where(name => name.StartsWith($"Boundary.{layer}.", StringComparison.Ordinal)).ToArray();
            Assert.NotEmpty(group);
            return group;
        }).Select(name =>
        {
            using var reader = new StreamReader(tests.GetManifestResourceStream(name)!);
            return CSharpSyntaxTree.ParseText(reader.ReadToEnd(), path: name);
        }).ToArray();

        // The test host also loads both projects, Roslyn and the binary parser.
        // Start from platform assemblies so host copies cannot hide a back edge.
        var compilation = GeneratedBindings.Create(sources);
        var platform = Path.GetDirectoryName(typeof(object).Assembly.Location);
        var isolated = compilation.WithReferences(compilation.References.Where(reference =>
            Path.GetDirectoryName(reference.Display) == platform));
        // The public generation options expose Roslyn's LanguageVersion.
        if (layers.Contains("Codegen"))
            isolated = isolated.AddReferences(MetadataReference.CreateFromFile(typeof(LanguageVersion).Assembly.Location));
        Assert.NotNull(isolated.GetTypeByMetadataName(entry.FullName!));
        GeneratedBindings.AssertCompiles(isolated);
    }

    [Fact]
    public void TheAnalyzerAndRuntimeDoNotLoadEachOther()
    {
        var runtime = typeof(FfiBuf).Assembly;
        var generator = typeof(InteropArbitrator).Assembly;
        Assert.DoesNotContain(generator.GetReferencedAssemblies(), a => a.Name == runtime.GetName().Name);
        Assert.DoesNotContain(runtime.GetReferencedAssemblies(), a =>
            a.Name == generator.GetName().Name ||
            a.Name!.StartsWith("Microsoft.CodeAnalysis", StringComparison.Ordinal) ||
            a.Name.StartsWith("AsmResolver", StringComparison.Ordinal));
    }
}
