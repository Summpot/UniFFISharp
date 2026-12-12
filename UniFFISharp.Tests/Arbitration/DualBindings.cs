using System.Collections.Generic;
using System.IO;
using Microsoft.CodeAnalysis;
using Xunit;

namespace UniFFISharp.Tests;

public partial class SignatureArbitrationAndPartialMethodTests
{
    private static GeneratorDriverRunResult RunDual(BoltTestLibrary library, string? source = null, bool? warn = null)
    {
        var options = new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.UniFFI"] = "true",
            ["build_property.UniFFIEngine"] = "Dual",
            ["build_property.UniFFIEnginePrefer"] = "Auto"
        };
        if (warn.HasValue)
            options["build_property.UniFFIWarnSuboptimalEngine"] = warn.Value ? "true" : "false";
        return GeneratedBindings.RunAndCompile(library, options, source);
    }

    [Fact]
    public void IncrementalGenerator_ArbitratesAndSelectsFastestEnginePerSignature()
    {
        // Create Bolt envelope with 2 functions: 'add' (infallible scalar) and 'parse_positive' (fallible scalar)
        const string boltJson = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["sample", "crate"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["sample", "crate"]}},
                  "decls": [
                    {
                      "Function": {
                        "name": {"parts": ["add"]},
                        "symbol": "boltffi_sample_crate_add",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "I64"}}},
                          "params": [
                            {"name": {"parts": ["a"]}, "plan": {"Direct": {"Primitive": "I64"}}},
                            {"name": {"parts": ["b"]}, "plan": {"Direct": {"Primitive": "I64"}}}
                          ]
                        }
                      }
                    },
                    {
                      "Function": {
                        "name": {"parts": ["parse", "positive"]},
                        "symbol": "boltffi_sample_crate_parse_positive",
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

        using var library = new BoltTestLibrary(boltJson);

        // With only a BoltFFI export both methods must be retained.
        var single = RunDual(library);
        string onlyBolt = Assert.Single(single.GeneratedTrees,
            tree => tree.FilePath.Contains("BoltFFIBindings.sample_crate.g.cs")).ToString();
        Assert.Contains("public static long Add(long a, long b)", onlyBolt);
        Assert.Contains("public static long ParsePositive(long val)", onlyBolt);

        // Export the same two functions through a UniFFI sidecar.
        // FUNC add(i64, i64) -> i64 and parse_positive(i64) -> Result<i64, Fault>.
        byte[] add = [0, 12, .. "sample_crate"u8, 3, .. "add"u8, 0, 0, 2,
            1, (byte)'a', 7, 0, 0, 1, (byte)'b', 7, 0, 0, 7, 0, 0];
        byte[] parse = [0, 12, .. "sample_crate"u8, 14, .. "parse_positive"u8, 0, 0, 1,
            3, .. "val"u8, 7, 0, 0, 23, 7, 14, 12, .. "sample_crate"u8, 5, .. "Fault"u8, 0, 0];
        byte[] fault = [3, 12, .. "sample_crate"u8, 5, .. "Fault"u8, 0, 2, 0, 1,
            7, .. "Invalid"u8, 0, 0, 0, 0, 0, 0];
        File.WriteAllBytes(Path.ChangeExtension(library.LibraryPath, ".a"), NativeObjectFixture.Archive(
            ("add.obj", NativeObjectFixture.Coff(add, "UNIFFI_META_ADD")),
            ("parse.obj", NativeObjectFixture.Coff(parse, "UNIFFI_META_PARSE")),
            ("fault.obj", NativeObjectFixture.Coff(fault, "UNIFFI_META_FAULT"))));

        var runResult = RunDual(library);

        string bolt = Assert.Single(runResult.GeneratedTrees,
            tree => tree.FilePath.Contains("BoltFFIBindings.sample_crate.g.cs")).ToString();
        string uni = Assert.Single(runResult.GeneratedTrees,
            tree => tree.FilePath.Contains("UniFFIBindings.sample_crate.g.cs")).ToString();
        Assert.Contains("public static long Add(long a, long b)", bolt);
        Assert.DoesNotContain("public static long ParsePositive(", bolt);
        Assert.Contains("public static long ParsePositive(long val)", uni);
        Assert.DoesNotContain("public static long Add(", uni);
        Assert.DoesNotContain(runResult.Diagnostics, d => d.Id == "UFFI0021");
    }

    [Fact]
    public void IncrementalGenerator_UserPartialMethodOverride_EmitsPartialImplementation()
    {
        const string boltJson = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["sample", "math"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["sample", "math"]}},
                  "decls": [
                    {
                      "Function": {
                        "name": {"parts": ["compute"]},
                        "symbol": "boltffi_sample_math_compute",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "I32"}}},
                          "params": [{"name": {"parts": ["x"]}, "plan": {"Direct": {"Primitive": "I32"}}}]
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        using var library = new BoltTestLibrary(boltJson);

        // User declared partial method with [PreferBoltFFI]
        const string userSource = """
            using UniFFISharp;

            namespace SampleMath;

            public static partial class SampleMathMethods
            {
                [PreferBoltFFI]
                public static partial int Compute(int x);
            }
            """;
        var runResult = RunDual(library, userSource);

        var boltTree = Assert.Single(runResult.GeneratedTrees,
            tree => tree.FilePath.Contains("BoltFFIBindings.sample_math.g.cs"));
        string boltText = boltTree.GetText().ToString();

        // BoltFFI detected the partial method declaration and emitted 'public static partial int Compute(int x)'
        Assert.Contains("public static partial int Compute(int x)", boltText);
    }
}
