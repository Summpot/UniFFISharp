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
using UniFFISharp.Generator.PeParser;
using Xunit;

namespace UniFFISharp.Tests;

public class GeneratorBoundaryTests
{
    [Fact]
    public void UniFfiMetadataCompilesIndependently() => Compile(typeof(MetadataReader), "Metadata/UniFFI");

    [Fact]
    public void BoltFfiMetadataCompilesIndependently() => Compile(typeof(BoltFfiMetadataEnvelope), "Metadata/BoltFFI");

    [Fact]
    public void UniFfiBinaryReaderNeedsOnlyItsOwnMetadata() =>
        Compile(typeof(PeMetadataExtractor), "Metadata/UniFFI", "Binary/Shared", "Binary/UniFFI");

    [Fact]
    public void BoltFfiBinaryReaderNeedsOnlyItsOwnMetadata() =>
        Compile(typeof(BoltFfiMetadataExtractor), "Metadata/BoltFFI", "Binary/Shared", "Binary/BoltFFI");

    [Fact]
    public void EngineSelectionNeedsOnlyMetadataAndNamingRules() =>
        Compile(typeof(InteropArbitrator), "Metadata/UniFFI", "Metadata/BoltFFI", "Arbitration");

    [Fact]
    public void UniFfiEmitterNeedsOnlyItsOwnMetadataAndSharedContracts() =>
        Compile(typeof(CodeGenerator), "Metadata/UniFFI", "Codegen/Shared", "Codegen/UniFFI");

    [Fact]
    public void BoltFfiEmitterNeedsOnlyItsOwnMetadataAndSharedContracts() =>
        Compile(typeof(BoltFfiCodeGenerator), "Metadata/BoltFFI", "Codegen/Shared", "Codegen/BoltFFI");

    private static void Compile(Type entry, params string[] layers)
    {
        var tests = typeof(GeneratorBoundaryTests).Assembly;
        var files = tests.GetManifestResourceNames();
        var sources = layers.Prepend("Metadata/Shared").SelectMany(layer =>
        {
            var group = files.Where(name =>
                name.Replace('\\', '/').StartsWith($"Boundary/{layer}/", StringComparison.Ordinal)).ToArray();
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
        if (layers.Contains("Codegen/Shared"))
            isolated = isolated.AddReferences(MetadataReference.CreateFromFile(typeof(LanguageVersion).Assembly.Location));
        if (layers.Contains("Binary/Shared"))
        {
            // Use the analyzer's own parser assemblies, even on hosts that preload another version.
            var analyzer = entry.Assembly;
            foreach (string parser in analyzer.GetManifestResourceNames().Where(n =>
                n.StartsWith("AsmResolver.", StringComparison.Ordinal) && n.EndsWith(".dll", StringComparison.Ordinal)))
            {
                using var stream = analyzer.GetManifestResourceStream(parser)!;
                isolated = isolated.AddReferences(MetadataReference.CreateFromStream(stream));
            }
        }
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
