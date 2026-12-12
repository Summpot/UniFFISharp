using Microsoft.CodeAnalysis;
using Xunit;

namespace UniFFISharp.Tests;

public partial class SignatureArbitrationAndPartialMethodTests
{
    private const string FallibleScalar = """
        {
          "magic": "boltffi.bindings",
          "format": {"major": 0, "minor": 1},
          "surface": "Native",
          "package": {"name": {"parts": ["sample", "warn"]}},
          "bindings": {
            "Native": {
              "package": {"name": {"parts": ["sample", "warn"]}},
              "decls": [
                {
                  "Function": {
                    "name": {"parts": ["parse", "positive"]},
                    "symbol": "boltffi_sample_warn_parse_positive",
                    "callable": {
                      "execution": "Sync",
                      "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "I64"}}},
                      "params": [{"name": {"parts": ["val"]}, "plan": {"Direct": {"Primitive": "I64"}}}],
                      "error": {"kind": "BoltError"}
                    }
                  }
                }
              ]
            }
          }
        }
        """;

    [Fact]
    public void IncrementalGenerator_SuboptimalMissingExport_EmitsUFFI0021Warning()
    {
        // Crate with a fallible scalar only in BoltFFI (parse_positive)
        using var library = new BoltTestLibrary(FallibleScalar);

        var runResult = RunDual(library, warn: true);

        var diag = Assert.Single(runResult.Diagnostics, d => d.Id == "UFFI0021");
        Assert.Equal(DiagnosticSeverity.Warning, diag.Severity);
        string message = diag.GetMessage();
        Assert.Contains("ParsePositive", message);
        Assert.Contains("UniFFI", message);
        Assert.Contains("uniffi", message);
    }

    [Fact]
    public void IncrementalGenerator_SuboptimalWarningDisabled_DoesNotEmitUFFI0021()
    {
        using var library = new BoltTestLibrary(FallibleScalar);

        var runResult = RunDual(library, warn: false);

        Assert.DoesNotContain(runResult.Diagnostics, d => d.Id == "UFFI0021");
    }

    [Fact]
    public void IncrementalGenerator_SuboptimalMissingExport_ExplicitOverrideSuppressesWarning()
    {
        using var library = new BoltTestLibrary(FallibleScalar);

        // User declared partial method with explicit [PreferBoltFFI], intentionally choosing BoltFFI
        const string userSource = """
            using UniFFISharp;

            namespace SampleWarn;

            public static partial class SampleWarnMethods
            {
                [PreferBoltFFI]
                public static partial long ParsePositive(long val);
            }
            """;
        var runResult = RunDual(library, userSource, warn: true);

        Assert.DoesNotContain(runResult.Diagnostics, d => d.Id == "UFFI0021");
    }
}
