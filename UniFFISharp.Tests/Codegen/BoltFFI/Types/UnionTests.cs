using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiCodeGenerator_GeneratesDataEnumTaggedUnion()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["geometry", "model"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["geometry", "model"]}},
                  "decls": [
                    {
                      "Enum": {
                        "Data": {
                          "name": {"parts": ["geometry", "item"]},
                          "variants": [
                            {
                              "name": "Point",
                              "discriminant": 0,
                              "payload": {
                                "Tuple": [
                                  {"key": {"Index": 0}, "ty": {"Primitive": "F64"}},
                                  {"key": {"Index": 1}, "ty": {"Primitive": "F64"}}
                                ]
                              }
                            },
                            {
                              "name": "Circle",
                              "discriminant": 1,
                              "payload": {"Struct": [{"key": {"Name": "radius"}, "ty": {"Primitive": "F64"}}]}
                            },
                            {"name": "Empty", "discriminant": 2}
                          ]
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

        string source = BoltFfiCodeGenerator.Generate(env!, "geometry_model.dll", "Geometry.Model");

        // Verify abstract partial record
        Assert.Contains("public abstract partial record GeometryItem", source);
        Assert.Contains("internal static GeometryItem Decode(ref WireReader reader) =>", source);
        Assert.Contains("0 => new Point(reader.ReadF64(), reader.ReadF64()),", source);
        Assert.Contains("1 => new Circle(reader.ReadF64()),", source);
        Assert.Contains("2 => new Empty(),", source);
        Assert.Contains("internal abstract void Encode(WireWriter writer);", source);

        // Verify variant sealed records
        Assert.Contains("public sealed partial record Point(double Item0, double Item1) : GeometryItem", source);
        Assert.Contains("public sealed partial record Circle(double Radius) : GeometryItem", source);
        Assert.Contains("public sealed partial record Empty() : GeometryItem", source);
        Assert.Contains("writer.WriteU32(0);", source);
        Assert.Contains("writer.WriteF64(Item0);", source);
        Assert.Contains("writer.WriteF64(Item1);", source);
        Assert.Contains("writer.WriteU32(1);", source);
        Assert.Contains("writer.WriteF64(Radius);", source);
        Assert.Contains("writer.WriteU32(2);", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void BoltFfiCodeGenerator_GeneratesNativeUnionWhenOptionEnabled()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["geometry", "model"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["geometry", "model"]}},
                  "decls": [
                    {
                      "Enum": {
                        "Data": {
                          "name": {"parts": ["geometry", "item"]},
                          "variants": [
                            {
                              "name": "Point",
                              "discriminant": 0,
                              "payload": {
                                "Tuple": [
                                  {"key": {"Index": 0}, "ty": {"Primitive": "F64"}},
                                  {"key": {"Index": 1}, "ty": {"Primitive": "F64"}}
                                ]
                              }
                            },
                            {
                              "name": "Circle",
                              "discriminant": 1,
                              "payload": {"Struct": [{"key": {"Name": "radius"}, "ty": {"Primitive": "F64"}}]}
                            },
                            {"name": "Empty", "discriminant": 2}
                          ]
                        }
                      }
                    },
                    {
                      "Function": {
                        "name": {"parts": ["process", "item"]},
                        "symbol": "boltffi_function_process_item",
                        "callable": {
                          "params": [{"name": {"parts": ["item"]}, "ty": {"Option": {"Enum": "GeometryItem"}}}],
                          "returns": {"ty": {"Option": {"Enum": "GeometryItem"}}}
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

        var options = new CodeGeneratorOptions
        {
            UseNativeUnions = true
        };

        string source = BoltFfiCodeGenerator.Generate(env!, "geometry_model.dll", "Geometry.Model", options: options);

        // 1. Verify C# 15 Native Union declaration matching UniFFI
        Assert.Contains("public partial union GeometryItem(GeometryItem.Point, GeometryItem.Circle, GeometryItem.Empty)", source);
        Assert.DoesNotContain("public abstract partial record GeometryItem", source);

        // 2. Verify variant sealed records do NOT inherit from GeometryItem
        Assert.Contains("public sealed partial record Point(double Item0, double Item1);", source);
        Assert.DoesNotContain("public sealed partial record Point(double Item0, double Item1) : GeometryItem", source);
        Assert.Contains("public sealed partial record Circle(double Radius);", source);
        Assert.DoesNotContain("public sealed partial record Circle(double Radius) : GeometryItem", source);
        Assert.Contains("public sealed partial record Empty();", source);
        Assert.DoesNotContain("public sealed partial record Empty() : GeometryItem", source);

        // 3. Verify Decode wraps union instances
        Assert.Contains("0 => new GeometryItem(new Point(reader.ReadF64(), reader.ReadF64())),", source);
        Assert.Contains("1 => new GeometryItem(new Circle(reader.ReadF64())),", source);
        Assert.Contains("2 => new GeometryItem(new Empty()),", source);

        // 4. Verify Encode switches over this
        Assert.Contains("switch (this)", source);
        Assert.Contains("case Point v:", source);
        Assert.Contains("case Circle v:", source);
        Assert.Contains("case Empty:", source);

        // 5. Verify Option<NativeUnion> uses ReadOptionValue and WriteOptionValue (struct/value-type semantics)
        Assert.Contains("ReadOptionValue", source);
        Assert.Contains("WriteOptionValue", source);
    }
}
