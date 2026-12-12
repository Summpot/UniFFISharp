using System.Collections.Generic;
using System.IO;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class AsyncPartialTests
{
    [Theory]
    [InlineData("UniFFI", "", "UniFFI")]
    [InlineData("UniFFI", "[PreferUniFFI]", "UniFFI")]
    [InlineData("BoltFFI", "", "BoltFFI")]
    [InlineData("Dual", "", "BoltFFI")]
    [InlineData("Dual", "[PreferUniFFI]", "UniFFI")]
    [InlineData("Dual", "[PreferBoltFFI]", "BoltFFI")]
    public void TheManagedPartialDeclarationSelectsExactlyOneImplementation(string mode, string attribute, string owner)
    {
        using var library = CreateJobsLibrary();
        VerifyOwner(library, mode, attribute, owner);
    }

    private static BoltTestLibrary CreateJobsLibrary()
    {
        var library = new BoltTestLibrary("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Function":{"name":"fetch_value","symbol":"fetch","callable":{"execution":"Async","returns":{"ty":"I64"}}}}
            ]}}}
            """);
        // async fn fetch_value() -> i64
        byte[] function = [0, 4, .. "jobs"u8, 11, .. "fetch_value"u8, 0, 1, 0, 7, 0, 0];
        File.WriteAllBytes(Path.ChangeExtension(library.LibraryPath, ".a"), NativeObjectFixture.Archive(
            ("fetch.obj", NativeObjectFixture.Coff(function, "UNIFFI_META_FETCH"))));
        return library;
    }

    [Theory]
    [InlineData("[PreferUniFFI]", "", "UniFFI")]
    [InlineData("[PreferBoltFFI]", "[PreferUniFFI]", "UniFFI")]
    [InlineData("[PreferUniFFI]", "[PreferBoltFFI]", "BoltFFI")]
    [InlineData("[PreferBoltFFI]", "[PreferUniFFI, PreferBoltFFI]", "UniFFI")]
    [InlineData("[PreferUniFFI]", "[PreferBoltFFI, PreferUniFFI]", "BoltFFI")]
    public void MethodPreferencePrecedesTheClassAndFirstExplicitMarkerWins(string type, string method, string owner)
    {
        using var library = CreateJobsLibrary();
        VerifyOwner(library, "Dual", method, owner, type);
    }

    [Theory]
    [InlineData("PreferUniFFI", "UniFFI")]
    [InlineData("global::UniFFISharp.PreferUniFFIAttribute", "UniFFI")]
    [InlineData("Pick", "UniFFI")]
    [InlineData("Other", "BoltFFI")]
    public void ClassPreferenceWithoutAMethodDeclaration(string marker, string owner)
    {
        using var library = CreateJobsLibrary();
        var options = new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.UniFFI"] = "true",
            ["build_property.UniFFIEngine"] = "Dual"
        };
        var run = GeneratedBindings.RunAndCompile(library, options, $$"""
            using UniFFISharp;
            using Pick = UniFFISharp.PreferUniFFIAttribute;
            using Other = System.ObsoleteAttribute;
            namespace Jobs;
            [{{marker}}]
            public static partial class JobsMethods { }
            """);
        var tree = Assert.Single(run.GeneratedTrees, t => t.ToString().Contains("Task<long> FetchValueAsync("));
        Assert.EndsWith(owner + "Bindings.jobs.g.cs", tree.FilePath);
    }

    private static void VerifyOwner(BoltTestLibrary library, string mode, string attribute, string owner, string type = "")
    {
        var options = new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.UniFFI"] = "true",
            ["build_property.UniFFIEngine"] = mode,
            ["build_property.UniFFIWarnSuboptimalEngine"] = (attribute.Length > 0).ToString()
        };
        string consumer = $$"""
            using System.Threading;
            using System.Threading.Tasks;
            using UniFFISharp;
            namespace Jobs;
            {{type}}
            public static partial class JobsMethods
            {
                {{attribute}}
                public static partial Task<long> FetchValueAsync(CancellationToken cancellationToken);
            }
            """;
        var run = GeneratedBindings.RunAndCompile(library, options, consumer);
        var tree = Assert.Single(run.GeneratedTrees, t => t.ToString().Contains("Task<long> FetchValueAsync("));
        Assert.EndsWith(owner + "Bindings.jobs.g.cs", tree.FilePath);
        Assert.Contains("public static partial Task<long> FetchValueAsync(", tree.ToString());
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "UFFI0021");
    }

    [Theory]
    [InlineData("FetchValueAsync")]
    [InlineData("FetchValue")]
    [InlineData("fetch_value")]
    public void StandaloneUniFfiAliasesHideOnlyTheWrapper(string key)
    {
        var component = new ComponentInterface
        {
            CrateName = "jobs", Functions = { new FnMetadata { Name = "fetch_value", IsAsync = true } }
        };
        var options = new CodeGeneratorOptions
        {
            MethodConfigs = new Dictionary<string, MethodEmissionConfig> { [key] = new() { EmitMethod = false } }
        };
        // Standalone clients can provide conflicting aliases. Preserve the
        // existing priority of the unsuffixed and native spellings.
        if (key != "FetchValueAsync") options.MethodConfigs["FetchValueAsync"] = new() { EmitMethod = true };
        var source = CodeGenerator.Generate(component, "jobs.dll", null, options);
        Assert.DoesNotContain("class JobsMethods", source);
        Assert.Contains("extern ulong uniffi_jobs_fn_func_fetch_value(", source);
        GeneratedBindings.AssertCompiles(source);
    }
}
