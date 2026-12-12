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
    public void SelectBestEngine_InfalliblePureScalar_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "add",
            ReturnType = UniFFIType.Primitive(TypeKind.Int64),
            Inputs = [
                new() { Name = "a", Type = UniFFIType.Primitive(TypeKind.Int64) },
                new() { Name = "b", Type = UniFFIType.Primitive(TypeKind.Int64) }
            ],
            Throws = null
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["add"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Int64 },
            Parameters = [
                new() { Name = "a", Type = new() { Kind = BoltFfiTypeKind.Int64 } },
                new() { Name = "b", Type = new() { Kind = BoltFfiTypeKind.Int64 } }
            ],
            HasError = false
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_FalliblePureScalar_SelectsUniFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "parse_positive",
            ReturnType = UniFFIType.Primitive(TypeKind.Int64),
            Inputs = [new() { Name = "value", Type = UniFFIType.Primitive(TypeKind.Int64) }],
            Throws = new() { Kind = TypeKind.Enum, Name = "BenchError" }
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["parse", "positive"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Int64 },
            Parameters = [new() { Name = "value", Type = new() { Kind = BoltFfiTypeKind.Int64 } }],
            HasError = true
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.UniFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_UserOverride_OverridesDefault()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "add",
            ReturnType = UniFFIType.Primitive(TypeKind.Int64),
            Inputs = [new() { Name = "a", Type = UniFFIType.Primitive(TypeKind.Int64) }]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["add"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Int64 },
            Parameters = [new() { Name = "a", Type = new() { Kind = BoltFfiTypeKind.Int64 } }]
        };

        // Default would be BoltFFI, but user override forces UniFFI
        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn, GeneratorEngine.UniFFI);
        Assert.Equal(GeneratorEngine.UniFFI, winner);

        // Fallible scalar default would be UniFFI, but user override forces BoltFFI
        uniffiFn.Throws = new() { Kind = TypeKind.Enum };
        boltFn.HasError = true;
        winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn, GeneratorEngine.BoltFFI);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_FallibleCStyleEnum_SelectsUniFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "parse_level",
            ReturnType = new() { Kind = TypeKind.Enum, Name = "LogLevel" },
            Inputs = [new() { Name = "code", Type = UniFFIType.Primitive(TypeKind.Int32) }],
            Throws = new() { Kind = TypeKind.Enum, Name = "BenchError" }
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["parse", "level"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Enum, IsCStyleEnum = true, CustomTypeName = "LogLevel" },
            Parameters = [new() { Name = "code", Type = new() { Kind = BoltFfiTypeKind.Int32 } }],
            HasError = true
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.UniFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_InfallibleCStyleEnum_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "get_level",
            ReturnType = new() { Kind = TypeKind.Enum, Name = "LogLevel" },
            Inputs = [],
            Throws = null
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["get", "level"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Enum, IsCStyleEnum = true, CustomTypeName = "LogLevel" },
            Parameters = [],
            HasError = false
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }

    [Fact]
    public void SelectBestEngine_TaggedUnionAst_SelectsBoltFFI()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "eval_tagged_union",
            ReturnType = UniFFIType.Primitive(TypeKind.UInt64),
            Inputs = [
                new() { Name = "ast", Type = new() { Kind = TypeKind.Enum, Name = "BenchTaggedUnion" } }
            ]
        };

        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["eval", "tagged", "union"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.UInt64 },
            Parameters = [
                new() { Name = "ast", Type = new() { Kind = BoltFfiTypeKind.Enum, IsCStyleEnum = false, CustomTypeName = "BenchTaggedUnion" } }
            ]
        };

        var winner = InteropArbitrator.SelectBestEngine(uniffiFn, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, winner);
    }
}
