using System.Linq;
using Microsoft.CodeAnalysis;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Fact]
    public void MultiCrateGeneratedCode_UsesMethodLevelSkipLocalsInit_WithoutCS0579()
    {
        var ci1 = new ComponentInterface
        {
            CrateName = "alpha_crate",
            Namespace = "MultiCrate.Alpha",
            Functions =
            {
                new FnMetadata
                {
                    Name = "ping_alpha",
                    Inputs = { new FnParamMetadata { Name = "s", Type = UniFFIType.Primitive(TypeKind.String) } },
                    ReturnType = UniFFIType.Primitive(TypeKind.String)
                }
            }
        };
        var ci2 = new ComponentInterface
        {
            CrateName = "beta_crate",
            Namespace = "MultiCrate.Beta",
            Functions =
            {
                new FnMetadata
                {
                    Name = "ping_beta",
                    Inputs = { new FnParamMetadata { Name = "x", Type = UniFFIType.Primitive(TypeKind.Int64) } },
                    ReturnType = UniFFIType.Primitive(TypeKind.Int64)
                }
            }
        };

        var boltEnv1 = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
             "package":{"name":{"parts":["alpha_bolt"]}},
             "bindings":{"Native":{"decls":[{"Function":{"name":{"parts":["fast_a"]},"symbol":{"name":"boltffi_a"},"callable":{"receiver":null,"params":[],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}}},"error":"None","execution":"Synchronous"}}]}}}
            """)!;
        var boltEnv2 = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
             "package":{"name":{"parts":["beta_bolt"]}},
             "bindings":{"Native":{"decls":[{"Function":{"name":{"parts":["fast_b"]},"symbol":{"name":"boltffi_b"},"callable":{"receiver":null,"params":[],"returns":{"plan":{"DirectViaReturnSlot":{"ty":"I64"}}}},"error":"None","execution":"Synchronous"}}]}}}
            """)!;

        string u1 = CodeGenerator.Generate(ci1, "alpha.dll");
        string u2 = CodeGenerator.Generate(ci2, "beta.dll");
        string b1 = BoltFfiCodeGenerator.Generate(boltEnv1, "alpha.dll", "MultiCrate.AlphaBolt");
        string b2 = BoltFfiCodeGenerator.Generate(boltEnv2, "beta.dll", "MultiCrate.BetaBolt");

        foreach (string src in new[] { u1, u2, b1, b2 })
        {
            Assert.DoesNotContain("[module: SkipLocalsInit]", src);
            Assert.DoesNotContain("[module: global::System.Runtime.CompilerServices.SkipLocalsInit]", src);
            Assert.Contains("SkipLocalsInit", src);
        }

        var compilation = GeneratedBindings.Preview(u1, u2, b1, b2);
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.Empty(errors);
        GeneratedBindings.AssertCompiles(compilation);
    }
}
