using System;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class SignatureShapeTests
{
    [Theory]
    [InlineData("input_flag", "INPUT_FLAG")]
    [InlineData("input_flag", "inputFlag")]
    [InlineData("input_flag", "input-flag")]
    [InlineData("input_flag", "input flag")]
    public void EnumClassificationUsesTheFirstMatchingParameter(string uniName, string boltName)
    {
        var uni = new FnMetadata
        {
            Inputs = [new() { Name = uniName, Type = new() { Kind = TypeKind.Enum } }],
            Throws = new() { Kind = TypeKind.Enum }
        };
        var bolt = new BoltFfiFunctionDecl
        {
            Parameters =
            [
                new() { Name = "other", Type = new() { Kind = BoltFfiTypeKind.Enum, IsCStyleEnum = false } },
                new() { Name = boltName, Type = new() { Kind = BoltFfiTypeKind.Enum, IsCStyleEnum = true } },
                new() { Name = uniName, Type = new() { Kind = BoltFfiTypeKind.Enum, IsCStyleEnum = false } }
            ]
        };

        Assert.Equal(InteropEngine.UniFFI, InteropArbitrator.SelectBestEngine(uni, bolt));
        bolt.Parameters.Reverse();
        Assert.Equal(InteropEngine.BoltFFI, InteropArbitrator.SelectBestEngine(uni, bolt));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void AStringResultAllowsScalarInputsAndAtMostOneString(int strings, bool useUni)
    {
        var uni = new FnMetadata
        {
            Inputs = [new() { Name = "id", Type = new() { Kind = TypeKind.Int32 } }],
            ReturnType = new() { Kind = TypeKind.Option, InnerType = new() { Kind = TypeKind.String } }
        };
        var bolt = new BoltFfiFunctionDecl
        {
            Parameters = [new() { Name = "id", Type = new() { Kind = BoltFfiTypeKind.Int32 } }],
            ReturnType = new() { Kind = BoltFfiTypeKind.Option, InnerType = new() { Kind = BoltFfiTypeKind.String } }
        };
        for (int i = 0; i < strings; i++)
        {
            uni.Inputs.Add(new() { Name = $"s{i}", Type = new() { Kind = TypeKind.String } });
            bolt.Parameters.Add(new() { Name = $"s{i}", Type = new() { Kind = BoltFfiTypeKind.String } });
        }

        var expected = useUni ? InteropEngine.UniFFI : InteropEngine.BoltFFI;
        Assert.Equal(expected, InteropArbitrator.PredictOptimalEngine(uni, null).Optimal);
        Assert.Equal(expected, InteropArbitrator.PredictOptimalEngine(null, bolt).Optimal);
        Assert.Equal(expected, InteropArbitrator.SelectBestEngine(uni, bolt));

        // When both exist the UniFFI input list controls scalar and echo predictions.
        bolt.Parameters.Add(new() { Name = "extra", Type = new() { Kind = BoltFfiTypeKind.Bytes } });
        Assert.Equal(expected, InteropArbitrator.SelectBestEngine(uni, bolt));
        Assert.Equal(InteropEngine.BoltFFI, InteropArbitrator.PredictOptimalEngine(null, bolt).Optimal);
    }

    [Fact]
    public void AFlatFallibleUniExportDoesNotNeedAnExplicitBoltResult()
    {
        var uni = new FnMetadata { ReturnType = new() { Kind = TypeKind.Int32 }, Throws = new() { Kind = TypeKind.Enum } };
        var bolt = new BoltFfiFunctionDecl { ReturnType = null! };
        Assert.Equal(InteropEngine.UniFFI, InteropArbitrator.SelectBestEngine(uni, bolt));
    }

    [Fact]
    public void AScalarPredictionDoesNotNormalizeOtherParameterNames()
    {
        var uni = new FnMetadata { ReturnType = new() { Kind = TypeKind.Boolean } };
        var bolt = new BoltFfiFunctionDecl { ReturnType = new() { Kind = BoltFfiTypeKind.Bool } };
        for (int i = 0; i < 32; i++)
        {
            uni.Inputs.Add(new() { Name = $"my_field_{i}", Type = new() { Kind = TypeKind.Int64 } });
            bolt.Parameters.Add(new() { Name = $"myField{i}", Type = new() { Kind = BoltFfiTypeKind.Int64 } });
        }

        _ = InteropArbitrator.PredictOptimalEngine(uni, bolt);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var prediction = InteropArbitrator.PredictOptimalEngine(uni, bolt);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(InteropEngine.BoltFFI, prediction.Optimal);
        Assert.Contains("status channel", prediction.Reason);
        Assert.True(allocated < 1024, $"Allocated {allocated} bytes for 32 scalar inputs");
    }
}
