using System.Collections.Generic;
using System.Threading.Tasks;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiGenerationIsolationTests
{
    private static BoltFfiMetadataEnvelope ColorLibrary()
    {
        var envelope = new BoltFfiMetadataEnvelope { Magic = "boltffi.bindings" };
        envelope.Package.Name.Parts.Add("palette");
        envelope.Bindings.Native = new BoltFfiNativeBindings { Package = envelope.Package };
        var function = new BoltFfiFunctionDecl
        {
            Symbol = "get_color",
            ReturnType = new BoltFfiType { Kind = BoltFfiTypeKind.Enum, CustomTypeName = "Color" }
        };
        function.Name.Parts.Add("get_color");
        envelope.Bindings.Native.Decls.Add(new BoltFfiDecl { Kind = BoltFfiDeclKind.Function, Function = function });
        return envelope;
    }

    [Theory]
    [InlineData(null, "Palette")]
    [InlineData("global::Data", "Data")]
    public void GlobalQualifierIsEmittedOnceOnlyOnReferences(string? mapped, string expected)
    {
        var names = mapped == null ? null : new Dictionary<string, string> { ["Color"] = mapped };
        string source = BoltFfiCodeGenerator.Generate(ColorLibrary(), "test.dll", "global::Palette",
            additionalUsings: [" global::Data "], typeToNamespace: names);
        Assert.Contains("namespace Palette", source);
        Assert.Contains("using Data;", source);
        Assert.Contains($"global::{expected}.Color get_color()", source);
        Assert.DoesNotContain("global::global::", source);
    }

    [Fact]
    public void ReentrantGenerationDuringUsingEnumerationKeepsOuterTypeMappings()
    {
        var envelope = ColorLibrary();
        IEnumerable<string> Usings()
        {
            var inner = BoltFfiCodeGenerator.Generate(envelope, "inner.dll", "Inner");
            Assert.Contains("global::Inner.Color get_color()", inner);
            yield return "Shared";
        }

        var mapping = new Dictionary<string, string> { ["Color"] = "Shared" };
        string Generate(IEnumerable<string> imports) => BoltFfiCodeGenerator.Generate(
            envelope, "outer.dll", "Outer", additionalUsings: imports, typeToNamespace: mapping);

        string expected = Generate(["Shared"]);
        Assert.Contains("global::Shared.Color get_color()", expected);
        Assert.Equal(expected, Generate(Usings()));
    }

    [Fact]
    public void ParallelCallsCanReuseMetadataWithDifferentNamespaces()
    {
        var envelope = ColorLibrary();
        Parallel.For(0, 32, i =>
        {
            string source = BoltFfiCodeGenerator.Generate(envelope, "test.dll", $"Test{i}");
            Assert.Contains($"global::Test{i}.Color get_color()", source);
        });
    }
}
