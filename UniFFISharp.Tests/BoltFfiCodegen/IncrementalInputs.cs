using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void IncrementalGenerator_ExecutesAndEmitsBoltFFIBindings()
    {
        const string boltJson = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["mock", "pkg"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["mock", "pkg"]}},
                  "decls": [
                    {
                      "Record": {
                        "Direct": {
                          "name": {"parts": ["sample", "data"]},
                          "fields": [{"key": {"Name": "id"}, "ty": {"Primitive": "I32"}}]
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        using var library = new BoltTestLibrary(boltJson);

        var options = new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.UniFFI"] = "true",
            ["build_property.UniFFIEngine"] = "Dual",
            ["build_property.UniFFIEnginePrefer"] = "PreferBoltFFI"
        };

        var runResult = GeneratedBindings.RunAndCompile(library, options);

        Assert.Contains(runResult.GeneratedTrees, t => t.FilePath.Contains("BoltFFIBindings.mock_pkg.g.cs"));

        var boltTree = runResult.GeneratedTrees.First(t => t.FilePath.Contains("BoltFFIBindings.mock_pkg.g.cs"));
        string text = boltTree.GetText().ToString();
        Assert.Contains("public partial record struct SampleData(int Id)", text);
    }

    [Fact]
    public void IncrementalGenerator_EngineUniFFI_IgnoresBoltFFI()
    {
        const string boltJson = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["mock", "pkg"]}},
              "bindings": {"Native": {"package": {"name": {"parts": ["mock", "pkg"]}}, "decls": []}}
            }
            """;

        using var library = new BoltTestLibrary(boltJson);

        var options = new Dictionary<string, string>
        {
            ["build_metadata.AdditionalFiles.UniFFI"] = "true",
            ["build_property.UniFFIEngine"] = "UniFFI" // Force UniFFI only
        };

        var runResult = GeneratedBindings.RunAndCompile(library, options);

        // When UniFFIEngine is UniFFI, BoltFFI bindings must NOT be emitted
        Assert.DoesNotContain(runResult.GeneratedTrees, t => t.FilePath.Contains("BoltFFIBindings"));
    }
}
