using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using UniFFISharp.Generator;
using Xunit;

namespace UniFFISharp.Tests;

public class AnalyzerDependencyTests
{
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
