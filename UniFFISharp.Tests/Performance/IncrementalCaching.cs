using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using UniFFISharp.Generator.PeParser;
using Xunit;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Fact]
    public void UniFFIGenerator_IncrementalCaching_And_NonMutatingMetadata_WorkEndToEnd()
    {
        string boltJson = """
            {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
             "package":{"name":{"parts":["inc_pkg"]}},
             "bindings":{"Native":{"decls":[
                {"Function":{"name":{"parts":["fast_mul"]},"symbol":{"name":"boltffi_fast_mul"},"callable":{"receiver":null,"params":[{"name":{"parts":["a"]},"payload":{"Value":{"Direct":{"ty":"I64"}}}},{"name":{"parts":["b"]},"payload":{"Value":{"Direct":{"ty":"I64"}}}}],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}}},"error":"None","execution":"Synchronous"}},
                {"Function":{"name":{"parts":["slow_div"]},"symbol":{"name":"boltffi_slow_div"},"callable":{"receiver":null,"params":[],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}}},"error":"None","execution":"Synchronous"}}
             ]}}}
            """;
        using var library = new BoltTestLibrary(boltJson);

        string userPartial = """
            using System.Runtime.InteropServices;

            namespace IncPkg;

            public static partial class IncPkgMethods
            {
                [SuppressGCTransition]
                public static partial long FastMul(long a, long b);
            }
            """;
        string unrelatedSourceV1 = """
            namespace App.Helpers;

            public class MathHelper
            {
                public int Compute() => 1;
            }
            """;
        string unrelatedSourceV2 = """
            namespace App.Helpers;

            public class MathHelper
            {
                public int Compute() => 999;
            }
            """;

        var parseOptions = new CSharpParseOptions(LanguageVersion.Preview);
        var treePartial = CSharpSyntaxTree.ParseText(userPartial, parseOptions, path: "IncPkgMethods.cs");
        var treeUnrelatedV1 = CSharpSyntaxTree.ParseText(unrelatedSourceV1, parseOptions, path: "MathHelper.cs");

        var compilationV1 = GeneratedBindings.Create(treePartial, treeUnrelatedV1);

        var driver = library.CreateDriver(new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.UniFFI"] = "true",
            ["build_property.UniFFIEngine"] = "Dual",
            ["build_property.UniFFISkipChecksums"] = "true"
        }, parseOptions, trackSteps: true);

        driver = driver.RunGenerators(compilationV1);
        var res1 = driver.GetRunResult().Results[0];
        string genText = res1.GeneratedSources.Single(s => s.HintName.StartsWith("BoltFFIBindings.")).SourceText.ToString();
        Assert.Contains("[SuppressGCTransition]", genText);
        string normalizedGen = genText.Replace("\r\n", "\n");
        Assert.Contains("[SuppressGCTransition]\n        [DllImport(NativeLib, EntryPoint = \"boltffi_fast_mul\"", normalizedGen);
        Assert.DoesNotContain("[SuppressGCTransition]\n        [DllImport(NativeLib, EntryPoint = \"boltffi_slow_div\"", normalizedGen);

        // Modify unrelated C# class body and re-run generator: final output step must be Cached
        var treeUnrelatedV2 = CSharpSyntaxTree.ParseText(unrelatedSourceV2, parseOptions, path: "MathHelper.cs");
        var compilationV2 = compilationV1.ReplaceSyntaxTree(treeUnrelatedV1, treeUnrelatedV2);
        driver = driver.RunGenerators(compilationV2);
        var res2 = driver.GetRunResult().Results[0];
        Assert.NotEmpty(res2.TrackedOutputSteps);
        foreach (var step in res2.TrackedOutputSteps.SelectMany(kv => kv.Value))
        {
            Assert.True(step.Outputs.All(o => o.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged));
        }

        // Metadata immutability test with ResolvedNamespace & SuppressTypeDefinitions & declsOverride
        var cachedEnv = BoltFfiMetadataExtractor.ExtractAll(library.LibraryPath).Single();
        var filtered = new List<BoltFfiDecl>(cachedEnv.Bindings.Native!.Decls);
        filtered.RemoveAll(d => d.DeclName == "SlowDiv");
        _ = BoltFfiCodeGenerator.Generate(cachedEnv, "inc_native.dll", "IncPkg", declsOverride: filtered);
        Assert.Equal(2, cachedEnv.Bindings.Native.Decls.Count);

        var cachedCi = new ComponentInterface
        {
            CrateName = "orig_crate",
            Namespace = "orig_ns",
            Objects = { new ObjectMetadata { Name = "ObjA" } },
            CallbackInterfaces = { new CallbackInterfaceMetadata { Name = "CbA" } }
        };
        _ = CodeGenerator.Generate(cachedCi, "inc_native.dll", null, new CodeGeneratorOptions
        {
            ResolvedNamespace = "Custom.Overridden",
            SuppressTypeDefinitions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ObjA", "CbA" }
        });
        Assert.Equal("orig_ns", cachedCi.Namespace);
        Assert.Single(cachedCi.Objects);
        Assert.Single(cachedCi.CallbackInterfaces);
    }
}
