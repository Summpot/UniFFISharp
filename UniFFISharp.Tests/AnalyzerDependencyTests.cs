using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using UniFFISharp.Generator;
using Xunit;

namespace UniFFISharp.Tests;

public class AnalyzerDependencyTests
{
    [Theory]
    [InlineData("AsmResolver", "AsmResolver")]
    [InlineData("ASMRESOLVER.PE, Version=6.0.0.0, Culture=neutral", "AsmResolver.PE")]
    [InlineData("asmresolver.pe.file", "AsmResolver.PE.File")]
    [InlineData("mResolver.PE.File", null)]
    [InlineData("PE", null)]
    [InlineData("AsmResolver.resources", null)]
    public void OnlyCompleteBundledNamesResolveOnLegacyHosts(string request, string? expected)
    {
        var resolved = AnalyzerDependencies.Resolve(new AssemblyName(request));
        Assert.Equal(expected, resolved?.GetName().Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ParserLoadsWithTheAnalyzerAndDoesNotPreventUnloading(bool alreadyLoaded)
    {
        var context = LoadAndUnload(alreadyLoaded);
        for (int attempt = 0; context.IsAlive && attempt < 10; attempt++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(context.IsAlive, "The compiler could not unload the analyzer context.");
    }

    // Keep the loader and every object it creates off the collecting stack.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference LoadAndUnload(bool alreadyLoaded)
    {
        var context = new AssemblyLoadContext("Analyzer", isCollectible: true);
        try
        {
            var image = File.ReadAllBytes(typeof(UniFFIGenerator).Assembly.Location);
            var generator = context.LoadFromStream(new MemoryStream(image));
            if (alreadyLoaded)
            {
                using var parser = generator.GetManifestResourceStream("AsmResolver.dll");
                context.LoadFromStream(parser!);
            }
            var instance = generator.CreateInstance(typeof(UniFFIGenerator).FullName!);
            Assert.NotNull(instance);
            var parserType = generator.GetType("UniFFISharp.Generator.PeParser.PeMetadataExtractor", true)!;
            Assert.Null(parserType.GetMethod("Extract", [typeof(byte[])])!.Invoke(null, [image]));
            string[] expected = ["AsmResolver", "AsmResolver.PE", "AsmResolver.PE.File"];
            var loaded = context.Assemblies.Where(a => a != generator).Select(a => a.GetName().Name).Order(StringComparer.Ordinal);
            Assert.Equal(expected, loaded);
            return new WeakReference(context);
        }
        finally
        {
            context.Unload();
        }
    }
}
