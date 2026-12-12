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
    public void Arbitrate_InfallibleScalar_MissingBoltFfi_ReportsSuboptimal()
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

        var decision = InteropArbitrator.Arbitrate(uniffiFn, null);
        Assert.Equal(GeneratorEngine.UniFFI, decision.SelectedEngine);
        Assert.Equal(GeneratorEngine.BoltFFI, decision.OptimalEngine);
        Assert.True(decision.IsSuboptimalMissingExport);
        Assert.Equal("boltffi", decision.MissingMacro);
        Assert.Contains("status channel", decision.PerformanceReason);
    }

    [Fact]
    public void Arbitrate_DirectRecord_MissingBoltFfi_ReportsSuboptimal()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "point_roundtrip",
            ReturnType = UniFFIType.Primitive(TypeKind.Record),
            Inputs = [new() { Name = "p", Type = UniFFIType.Primitive(TypeKind.Record) }]
        };

        var decision = InteropArbitrator.Arbitrate(uniffiFn, null);
        Assert.Equal(GeneratorEngine.UniFFI, decision.SelectedEngine);
        Assert.Equal(GeneratorEngine.BoltFFI, decision.OptimalEngine);
        Assert.True(decision.IsSuboptimalMissingExport);
        Assert.Equal("boltffi", decision.MissingMacro);
        Assert.Contains("zero-copy C-ABI", decision.PerformanceReason);
    }

    [Fact]
    public void Arbitrate_FallibleScalar_MissingUniFfi_ReportsSuboptimal()
    {
        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["divide"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.Int64 },
            Parameters = [
                new() { Name = "a", Type = new() { Kind = BoltFfiTypeKind.Int64 } },
                new() { Name = "b", Type = new() { Kind = BoltFfiTypeKind.Int64 } }
            ],
            HasError = true
        };

        var decision = InteropArbitrator.Arbitrate(null, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, decision.SelectedEngine);
        Assert.Equal(GeneratorEngine.UniFFI, decision.OptimalEngine);
        Assert.True(decision.IsSuboptimalMissingExport);
        Assert.Equal("uniffi", decision.MissingMacro);
        Assert.Contains("RAX", decision.PerformanceReason);
    }

    [Fact]
    public void Arbitrate_SingleStringReturn_MissingUniFfi_ReportsSuboptimal()
    {
        var boltFn = new BoltFfiFunctionDecl
        {
            Name = new() { Parts = ["get_name"] },
            ReturnType = new() { Kind = BoltFfiTypeKind.String },
            Parameters = [],
            HasError = false
        };

        var decision = InteropArbitrator.Arbitrate(null, boltFn);
        Assert.Equal(GeneratorEngine.BoltFFI, decision.SelectedEngine);
        Assert.Equal(GeneratorEngine.UniFFI, decision.OptimalEngine);
        Assert.True(decision.IsSuboptimalMissingExport);
        Assert.Equal("uniffi", decision.MissingMacro);
        Assert.Contains("RustBuffer lift", decision.PerformanceReason);
    }

    [Fact]
    public void Arbitrate_ExplicitOverride_SuppressesSuboptimal()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "add",
            ReturnType = UniFFIType.Primitive(TypeKind.Int64),
            Inputs = [new() { Name = "a", Type = UniFFIType.Primitive(TypeKind.Int64) }]
        };

        var decision = InteropArbitrator.Arbitrate(uniffiFn, null, GeneratorEngine.UniFFI);
        Assert.Equal(GeneratorEngine.UniFFI, decision.SelectedEngine);
        Assert.Equal(GeneratorEngine.BoltFFI, decision.OptimalEngine);
        Assert.False(decision.IsSuboptimalMissingExport);
    }

    [Fact]
    public void Arbitrate_UnsupportedBoltFfiSignature_SuppressesSuboptimal()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "custom_op",
            ReturnType = UniFFIType.Primitive(TypeKind.Custom),
            Inputs = []
        };

        var decision = InteropArbitrator.Arbitrate(uniffiFn, null);
        Assert.False(decision.IsSuboptimalMissingExport);
    }
}
