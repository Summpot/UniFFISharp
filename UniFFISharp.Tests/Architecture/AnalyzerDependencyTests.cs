using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.Generator;
using Xunit;

namespace UniFFISharp.Tests;

// An in-progress enumeration of even the default context's Assemblies can
// keep collectible assemblies alive. Run GC assertions without other tests
// loading code. Exercise overlapping analyzer loads explicitly below.
[CollectionDefinition(nameof(AnalyzerDependencyTests), DisableParallelization = true)]
public sealed class AnalyzerLoadCollection { }

[Collection(nameof(AnalyzerDependencyTests))]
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
        AssertUnloadable((context, generator, image) =>
        {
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
        });
    }

    [Theory]
    [InlineData("AsmResolver")]
    [InlineData("AsmResolver.PE.File")]
    [InlineData("AsmResolver.PE")]
    public void ConflictingHostAssemblyStaysInPlaceAndParserTypesKeepTheirIdentity(string dependency)
    {
        CheckReleased(LoadConflictingHost(dependency));
    }

    [Fact]
    public async Task ConcurrentHostsReleaseTheirAnalyzerAndParserContexts()
    {
        string[] dependencies = ["AsmResolver", "AsmResolver.PE", "AsmResolver.PE.File"];
        using var loaded = new Barrier(dependencies.Length);
        var hosts = dependencies.Select(name => Task.Factory.StartNew(
            () => LoadConflictingHost(name, loaded), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default));

        // All three hosts must overlap. Collect only after all loaders exit.
        foreach (var host in await Task.WhenAll(hosts)) CheckReleased(host);
    }

    private static (WeakReference Analyzer, WeakReference? Fallback) LoadConflictingHost(
        string dependency, Barrier? loaded = null)
    {
        WeakReference? fallback = null;
        var analyzer = LoadAndUnload((context, generator, _) =>
        {
            context.Resolving += static (_, _) => null;
            using var stream = new MemoryStream();
            Assert.True(GeneratedBindings.Create().WithAssemblyName(dependency).Emit(stream).Success);
            stream.Position = 0;
            var host = context.LoadFromStream(stream);
            using var bundled = generator.GetManifestResourceStream(dependency + ".dll");
            Assert.Throws<FileLoadException>(() => context.LoadFromStream(bundled!));

            Assert.NotNull(generator.CreateInstance(typeof(UniFFIGenerator).FullName!));
            Assert.Same(host, context.Assemblies.Single(a => a.GetName().Name == dependency));

            var references = generator.GetReferencedAssemblies().Where(a => a.Name!.StartsWith("AsmResolver", StringComparison.Ordinal));
            var parser = references.ToDictionary(a => a.Name!, context.LoadFromAssemblyName);
            Assert.Equal(3, parser.Count);
            Assert.NotSame(host, parser[dependency]);
            var isolated = AssemblyLoadContext.GetLoadContext(parser[dependency])!;
            Assert.NotSame(context, isolated);
            if (isolated.IsCollectible) fallback = new WeakReference(isolated);
            else Assert.Same(AssemblyLoadContext.Default, isolated);
            foreach (var reference in references)
            {
                Assert.Same(parser[reference.Name!], context.LoadFromAssemblyName(reference));
                Assert.Same(parser[reference.Name!], isolated.LoadFromAssemblyName(reference));
            }
            if (loaded != null) Assert.True(loaded.SignalAndWait(TimeSpan.FromSeconds(30)));
        });
        return (analyzer, fallback);
    }

    private static void CheckReleased((WeakReference Analyzer, WeakReference? Fallback) host)
    {
        AssertCollected(host.Analyzer);
        if (host.Fallback != null) AssertCollected(host.Fallback);
    }

    [Fact]
    public void NewerHostDependencyIsNotReplacedAndDoesNotPinTheAnalyzer()
    {
        AssertUnloadable(static (context, generator, _) =>
        {
            using var stream = new MemoryStream();
            var higher = GeneratedBindings.Preview("[assembly: System.Reflection.AssemblyVersion(\"99.0.0.0\")]");
            Assert.True(higher.WithAssemblyName("AsmResolver").Emit(stream).Success);
            stream.Position = 0;
            var host = context.LoadFromStream(stream);
            Assert.NotNull(generator.CreateInstance(typeof(UniFFIGenerator).FullName!));
            Assert.Same(host, context.Assemblies.Single(a => a.GetName().Name == "AsmResolver"));
        });
    }

    private static void AssertUnloadable(Action<AssemblyLoadContext, Assembly, byte[]> run)
    {
        AssertCollected(LoadAndUnload(run));
    }

    private static void AssertCollected(WeakReference context)
    {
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
    private static WeakReference LoadAndUnload(Action<AssemblyLoadContext, Assembly, byte[]> run)
    {
        var context = new AssemblyLoadContext("Analyzer", isCollectible: true);
        try
        {
            var image = File.ReadAllBytes(typeof(UniFFIGenerator).Assembly.Location);
            var generator = context.LoadFromStream(new MemoryStream(image));
            run(context, generator, image);
            return new WeakReference(context);
        }
        finally
        {
            context.Unload();
        }
    }
}
