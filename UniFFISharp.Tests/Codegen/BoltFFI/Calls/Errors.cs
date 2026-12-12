using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiCodeGenerator_Parity_ErrorEnum_UniffiExceptionParity()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "errors"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "errors"]}},
                  "decls": [
                    {
                      "Enum": {
                        "name": {"parts": ["storage", "error"]},
                        "doc": "Errors occurred during storage operations.",
                        "variants": [
                          {
                            "name": "NotFound",
                            "discriminant": 0,
                            "doc": "Item was not found.",
                            "payload": {
                              "Struct": [
                                {
                                  "key": {"Name": "key"},
                                  "ty": {"Primitive": "String"},
                                  "doc": "Missing key."
                                }
                              ]
                            }
                          },
                          {
                            "name": "PermissionDenied",
                            "discriminant": 1,
                            "doc": "Access is denied.",
                            "payload": {"Struct": [{"key": {"Name": "reason"}, "ty": {"Primitive": "String"}}]}
                          },
                          {"name": "Internal", "discriminant": 2}
                        ]
                      }
                    },
                    {
                      "Function": {
                        "name": {"parts": ["get", "item"]},
                        "symbol": "boltffi_parity_get_item",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"ty": {"Primitive": "Bytes"}},
                          "error": {"Enum": "StorageError"},
                          "params": [{"name": {"parts": ["key"]}, "plan": {"Direct": {"Primitive": "String"}}}]
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);

        string source = BoltFfiCodeGenerator.Generate(env!, "parity_errors.dll", "Parity.Errors");

        // 1. Error enum inherits from UniffiException
        Assert.Contains("public abstract partial class StorageError : UniffiException", source);
        Assert.Contains("public sealed partial class NotFound : StorageError", source);
        Assert.Contains("public sealed partial class PermissionDenied : StorageError", source);
        Assert.Contains("public sealed partial class Internal : StorageError", source);

        // 2. Decode method
        Assert.Contains("internal static StorageError Decode(ref WireReader reader)", source);

        // 3. Method throws decoded concrete exception
        Assert.Contains("var errReader = new WireReader(errBuf);", source);
        Assert.Contains("var errObj = global::Parity.Errors.StorageError.Decode(ref errReader);", source);
        Assert.Contains("if (errObj is global::System.Exception ex) throw ex;", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void BoltFfi_FallibleStringReturn_EmitsValidOutBufAndFree()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "fallible"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "fallible"]}},
                  "decls": [
                    {
                      "Function": {
                        "name": {"parts": ["format", "yaml"]},
                        "symbol": "boltffi_parity_fallible_format_yaml",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "String"}}},
                          "params": [{"name": {"parts": ["input"]}, "plan": {"Direct": {"Primitive": "String"}}}],
                          "error": {"kind": "BoltError"}
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);

        string source = BoltFfiCodeGenerator.Generate(env!, "mock_lib.dll", "Parity.Fallible");

        Assert.Contains("internal static extern FfiBuf boltffi_parity_fallible_format_yaml", source);
        Assert.Contains("out FfiBuf out_val", source);
        Assert.Contains("FfiBuf outNativeVal = default;", source);
        Assert.Contains("out outNativeVal", source);
        Assert.Contains("try { return outNativeVal.ReadString(); } finally { NativeMethods.boltffi_free_buf(outNativeVal); }", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void BoltFfi_FallibleBytesReturn_EmitsValidOutBufAndFree()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "fallible"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "fallible"]}},
                  "decls": [
                    {
                      "Function": {
                        "name": {"parts": ["build", "archive"]},
                        "symbol": "boltffi_parity_fallible_build_archive",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "Bytes"}}},
                          "params": [],
                          "error": {"kind": "BoltError"}
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);

        string source = BoltFfiCodeGenerator.Generate(env!, "mock_lib.dll", "Parity.Fallible");

        Assert.Contains("internal static extern FfiBuf boltffi_parity_fallible_build_archive", source);
        Assert.Contains("out FfiBuf out_val", source);
        Assert.Contains("FfiBuf outNativeVal = default;", source);
        Assert.Contains("out outNativeVal", source);
        Assert.Contains("try { return outNativeVal.ToArray(); } finally { NativeMethods.boltffi_free_buf(outNativeVal); }", source);

        GeneratedBindings.AssertCompiles(source);
    }
}
