using System.Collections.Generic;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void Arbitrate_ComplexRecordReturn_MissingBoltFfi_SelectsUniFfiWithoutWarning()
    {
        var ci = new ComponentInterface
        {
            Namespace = "Sample.Models",
            CrateName = "sample_models",
            Records = new List<RecordMetadata>
            {
                new()
                {
                    Name = "FolderSnapshot",
                    Fields = new List<FieldMetadata>
                    {
                        new() { Name = "id", Type = UniFFIType.Primitive(TypeKind.Int64) },
                        new() { Name = "retry_at", Type = new UniFFIType { Kind = TypeKind.Option, InnerType = UniFFIType.Primitive(TypeKind.Int64) } }
                    }
                }
            }
        };

        var uniffiFn = new FnMetadata
        {
            Name = "compute_snapshot",
            ReturnType = new UniFFIType { Kind = TypeKind.Record, Name = "FolderSnapshot" },
            Inputs = new List<FnParamMetadata>
            {
                new() { Name = "id", Type = UniFFIType.Primitive(TypeKind.Int64) }
            }
        };

        var (optimal, reason) = InteropArbitrator.PredictOptimalEngine(uniffiFn, null, ci);
        Assert.Equal(InteropEngine.UniFFI, optimal);
        Assert.Contains("record decoding", reason);

        var decision = InteropArbitrator.Arbitrate(uniffiFn, null, InteropEngine.Auto, ci);

        Assert.Equal(InteropEngine.UniFFI, decision.SelectedEngine);
        Assert.Equal(InteropEngine.UniFFI, decision.OptimalEngine);
        Assert.False(decision.IsSuboptimalMissingExport);
        Assert.Null(decision.PerformanceReason);
    }

    [Fact]
    public void Arbitrate_OptionRecordReturn_MissingBoltFfi_SelectsUniFfiWithoutWarning()
    {
        var uniffiFn = new FnMetadata
        {
            Name = "try_find_position",
            ReturnType = new UniFFIType
            {
                Kind = TypeKind.Option,
                InnerType = new UniFFIType { Kind = TypeKind.Record, Name = "GridPlacement" }
            },
            Inputs = new List<FnParamMetadata>
            {
                new() { Name = "span", Type = UniFFIType.Primitive(TypeKind.Int32) }
            }
        };

        var (optimal, reason) = InteropArbitrator.PredictOptimalEngine(uniffiFn, null);
        Assert.Equal(InteropEngine.UniFFI, optimal);
        Assert.Contains("record decoding", reason);

        var decision = InteropArbitrator.Arbitrate(uniffiFn, null, InteropEngine.Auto);

        Assert.Equal(InteropEngine.UniFFI, decision.SelectedEngine);
        Assert.Equal(InteropEngine.UniFFI, decision.OptimalEngine);
        Assert.False(decision.IsSuboptimalMissingExport);
        Assert.Null(decision.PerformanceReason);
    }
}
