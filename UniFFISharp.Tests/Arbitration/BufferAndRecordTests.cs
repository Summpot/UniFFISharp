using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;
using GeneratorEngine = UniFFISharp.Generator.Arbitration.InteropEngine;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public partial class SignatureArbitrationAndPartialMethodTests
{
    [Fact]
    public void SelectBestEngine_DirectBlittableStruct_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "point3d_roundtrip",
            ReturnType = new() { Kind = TypeKind.Record, Name = "Point3D" },
            Inputs = [new() { Name = "p", Type = new() { Kind = TypeKind.Record, Name = "Point3D" } }]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["point3d", "roundtrip"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Record, IsDirectRecord = true, CustomTypeName = "Point3D" },
            Parameters = [
                new() { Name = "p", Type = new() { Kind = BoltFfiTypeKind.Record, IsDirectRecord = true, CustomTypeName = "Point3D" } }
            ]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_ClassHandle_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "use_counter",
            ReturnType = UniFFIType.Primitive(TypeKind.Int32),
            Inputs = [
                new() { Name = "counter", Type = new() { Kind = TypeKind.Interface, Name = "BenchCounter" } }
            ]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["use", "counter"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Int32 },
            Parameters = [
                new() { Name = "counter", Type = new() { Kind = BoltFfiTypeKind.Class, CustomTypeName = "BenchCounter" } }
            ]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_ByteSlice_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "vec_u8_sum",
            ReturnType = UniFFIType.Primitive(TypeKind.UInt64),
            Inputs = [new() { Name = "data", Type = UniFFIType.Primitive(TypeKind.Bytes) }]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["vec", "u8", "sum"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.UInt64 },
            Parameters = [new() { Name = "data", Type = new() { Kind = BoltFfiTypeKind.Bytes } }]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_StringInput_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "string_len",
            ReturnType = UniFFIType.Primitive(TypeKind.Int32),
            Inputs = [new() { Name = "s", Type = UniFFIType.Primitive(TypeKind.String) }]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["string", "len"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Int32 },
            Parameters = [new() { Name = "s", Type = new() { Kind = BoltFfiTypeKind.String } }]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_StringEcho_SelectsUniFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "echo_string",
            ReturnType = UniFFIType.Primitive(TypeKind.String),
            Inputs = [new() { Name = "s", Type = UniFFIType.Primitive(TypeKind.String) }]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["echo", "string"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.String },
            Parameters = [new() { Name = "s", Type = new() { Kind = BoltFfiTypeKind.String } }]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.UniFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_OptionStringReturn_SelectsUniFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "get_optional_alias",
            ReturnType = new() { Kind = TypeKind.Option, InnerType = UniFFIType.Primitive(TypeKind.String) },
            Inputs = [new() { Name = "id", Type = UniFFIType.Primitive(TypeKind.UInt64) }]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["get", "optional", "alias"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Option, InnerType = new() { Kind = BoltFfiTypeKind.String } },
            Parameters = [new() { Name = "id", Type = new() { Kind = BoltFfiTypeKind.UInt64 } }]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.UniFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_ComplexCollection_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "pass_complex_entities",
            ReturnType = UniFFIType.Primitive(TypeKind.UInt64),
            Inputs = [
                new()
                {
                    Name = "entities",
                    Type = new()
                    {
                        Kind = TypeKind.Sequence,
                        InnerType = new() { Kind = TypeKind.Record, Name = "BenchComplexEntity" }
                    }
                }
            ]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["pass", "complex", "entities"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.UInt64 },
            Parameters = [
                new()
                {
                    Name = "entities",
                    Type = new()
                    {
                        Kind = BoltFfiTypeKind.Sequence,
                        InnerType = new()
                        {
                            Kind = BoltFfiTypeKind.Record,
                            IsDirectRecord = false,
                            CustomTypeName = "BenchComplexEntity"
                        }
                    }
                }
            ]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }
}
