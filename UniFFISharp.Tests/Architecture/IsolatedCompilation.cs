using System;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Xunit;

namespace UniFFISharp.Tests;

internal static class IsolatedCompilation
{
    internal static CSharpCompilation Create(params string[] layers)
    {
        var tests = typeof(IsolatedCompilation).Assembly;
        var files = tests.GetManifestResourceNames();
        var sources = layers.SelectMany(layer =>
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
        return compilation.WithReferences(compilation.References.Where(reference =>
            Path.GetDirectoryName(reference.Display) == platform));
    }
}
