using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using UniFFISharp.Generator;
using Xunit;

namespace UniFFISharp.Tests;

public class PreferenceMarkerTests
{
    [Fact]
    public void StandaloneMarkersMatchTheRuntimeWithInternalVisibility()
    {
        var input = GeneratedBindings.Create();
        var platform = Path.GetDirectoryName(typeof(object).Assembly.Location);
        input = input.WithReferences(input.References.Where(r => Path.GetDirectoryName(r.Display) == platform));
        var driver = CSharpGeneratorDriver.Create(new UniFFIGenerator()).RunAndCompile(input);
        var source = Assert.Single(driver.GetRunResult().Results.Single().GeneratedSources);
        Assert.Equal("UniFFIPreferenceAttributes.g.cs", source.HintName);
        Assert.Equal(SourceHashAlgorithm.Sha256, source.SourceText.ChecksumAlgorithm);
        var app = GeneratedBindings.Compile(input.AddSyntaxTrees(source.SyntaxTree));

        var markers = typeof(PreferUniFFIAttribute).Assembly.GetExportedTypes()
            .Where(t => t.Namespace == "UniFFISharp" && t.Name.StartsWith("Prefer", StringComparison.Ordinal)
                && t.IsAssignableTo(typeof(Attribute))).OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(markers);
        Assert.Equal(markers.Select(t => t.FullName), app.GetTypes().Select(t => t.FullName).Order(StringComparer.Ordinal));
        foreach (var marker in markers)
        {
            var generated = app.GetType(marker.FullName!, throwOnError: true)!;
            Assert.True(generated.IsNotPublic && generated.IsSealed);
            Assert.Equal(marker.BaseType, generated.BaseType);
            var expected = marker.GetCustomAttribute<AttributeUsageAttribute>()!;
            var actual = generated.GetCustomAttribute<AttributeUsageAttribute>()!;
            Assert.Equal(expected.ValidOn, actual.ValidOn);
            Assert.Equal(expected.AllowMultiple, actual.AllowMultiple);
            Assert.Equal(expected.Inherited, actual.Inherited);
        }
    }
}
