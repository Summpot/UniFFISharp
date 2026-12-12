using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiAndUniFFI_NativeUnion_PublicSignaturesAreIdentical()
    {
        // 1. Construct UniFFI ComponentInterface
        var ci = new ComponentInterface
        {
            CrateName = "drone_controller",
            Namespace = "DroneController"
        };
        ci.Enums.Add(new EnumMetadata
        {
            Name = "flight_command",
            Shape = EnumShape.Enum,
            Variants = new List<VariantMetadata>
            {
                new() { Name = "hover" },
                new()
                {
                    Name = "fly_to",
                    Fields = new List<FieldMetadata>
                    {
                        new() { Name = "latitude", Type = UniFFIType.Primitive(TypeKind.Float64) },
                        new() { Name = "longitude", Type = UniFFIType.Primitive(TypeKind.Float64) }
                    }
                }
            }
        });

        // 2. Construct matching BoltFFI metadata with Record preceding Enum in source JSON
        const string boltJson = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["drone", "controller"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["drone", "controller"]}},
                  "decls": [
                    {
                      "Record": {
                        "Direct": {
                          "name": {"parts": ["geo", "point"]},
                          "fields": [{"key": {"Name": "x"}, "ty": {"Primitive": "F64"}}]
                        }
                      }
                    },
                    {
                      "Enum": {
                        "Data": {
                          "name": {"parts": ["flight", "command"]},
                          "variants": [
                            {"name": "Hover", "discriminant": 0},
                            {
                              "name": "FlyTo",
                              "discriminant": 1,
                              "payload": {
                                "Struct": [
                                  {"key": {"Name": "latitude"}, "ty": {"Primitive": "F64"}},
                                  {"key": {"Name": "longitude"}, "ty": {"Primitive": "F64"}}
                                ]
                              }
                            }
                          ]
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(boltJson);
        Assert.NotNull(env);

        var options = new CodeGeneratorOptions
        {
            UseNativeUnions = true
        };

        ci.Records.Add(new RecordMetadata
        {
            Name = "geo_point",
            Fields = new List<FieldMetadata>
            {
                new() { Name = "x", Type = UniFFIType.Primitive(TypeKind.Float64) }
            }
        });

        string uniffiSource = CodeGenerator.Generate(ci, "drone.dll", null, options);
        string boltSource = BoltFfiCodeGenerator.Generate(env!, "drone.dll", "DroneController", options: options);

        // Assert public signature match exactly:
        // 1) Union declaration
        string unionDecl = "public partial union FlightCommand(FlightCommand.Hover, FlightCommand.FlyTo)";
        Assert.Contains(unionDecl, uniffiSource);
        Assert.Contains(unionDecl, boltSource);

        // 2) Hover variant (empty)
        string hoverDecl = "public sealed partial record Hover();";
        Assert.Contains(hoverDecl, uniffiSource);
        Assert.Contains(hoverDecl, boltSource);

        // 3) FlyTo variant (fields)
        string flyToDecl = "public sealed partial record FlyTo(double Latitude, double Longitude);";
        Assert.Contains(flyToDecl, uniffiSource);
        Assert.Contains(flyToDecl, boltSource);

        // 4) Neither should inherit from FlightCommand in native union mode
        Assert.DoesNotContain("Hover() : FlightCommand", uniffiSource);
        Assert.DoesNotContain("Hover() : FlightCommand", boltSource);
        Assert.DoesNotContain("FlyTo(double Latitude, double Longitude) : FlightCommand", uniffiSource);
        Assert.DoesNotContain("FlyTo(double Latitude, double Longitude) : FlightCommand", boltSource);

        // 5) Native Union must be emitted before Records (workaround for Roslyn #86005)
        int uniffiUnionPos = uniffiSource.IndexOf(unionDecl, StringComparison.Ordinal);
        int uniffiRecordPos = uniffiSource.IndexOf("GeoPoint", StringComparison.Ordinal);
        Assert.True(uniffiUnionPos < uniffiRecordPos, "UniFFI must emit union before records");

        int boltUnionPos = boltSource.IndexOf(unionDecl, StringComparison.Ordinal);
        int boltRecordPos = boltSource.IndexOf("GeoPoint", StringComparison.Ordinal);
        Assert.True(boltUnionPos < boltRecordPos, "BoltFFI must emit union before records even if record appeared first in JSON");
    }
}
