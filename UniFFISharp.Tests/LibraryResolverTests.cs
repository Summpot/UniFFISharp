using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using UniFFISharp.Helpers;
using Xunit;

namespace UniFFISharp.Tests;

public class LibraryResolverTests
{
    private sealed class NonRuntimeAssembly : Assembly { }

    [Fact]
    public void ARejectedRegistrationDoesNotPublishSuccessToTheNextCaller()
    {
        var assembly = new NonRuntimeAssembly();
        Assert.Throws<ArgumentException>(() => UniffiLibraryResolver.Register(assembly, "one", "one_contract"));
        Assert.Throws<ArgumentException>(() => UniffiLibraryResolver.Register(assembly, "two", "two_contract"));
    }

    [Fact]
    public void AllConcurrentCallersReturnWithAResolverInstalled()
    {
        var assembly = GeneratedBindings.Compile("internal class Marker { }");
        Parallel.For(0, 16, i =>
        {
            UniffiLibraryResolver.Register(assembly, "lib" + i, "contract" + i);
            // .NET permits only a single resolver on each assembly.
            Assert.Throws<InvalidOperationException>(() =>
                NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => 0));
        });
    }

    [Fact]
    public void AHostResolverRemainsInControlOfTheAssembly()
    {
        var assembly = GeneratedBindings.Compile("""
            using System.Runtime.InteropServices;
            public static class Host
            {
                [DllImport("uniffisharp_resolver_test")]
                public static extern void Run();
            }
            """);
        var rejected = new EntryPointNotFoundException("host");
        NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => throw rejected);
        UniffiLibraryResolver.Register(assembly, "uniffisharp_resolver_test", "contract");
        UniffiLibraryResolver.Register(assembly, "other", "other_contract");
        var run = assembly.GetType("Host", true)!.GetMethod("Run")!.CreateDelegate<Action>();
        Assert.Same(rejected, Record.Exception(run));
    }
}
