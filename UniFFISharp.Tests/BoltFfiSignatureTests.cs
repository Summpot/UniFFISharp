using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiSignatureTests
{
    [Fact]
    public void ActualAndHypotheticalExportsAgreeOnNestedTypes()
    {
        var element = BoltFfiType.Primitive(BoltFfiTypeKind.String);
        var set = new BoltFfiType { Kind = BoltFfiTypeKind.Set, InnerType = element };
        var map = new BoltFfiType { Kind = BoltFfiTypeKind.Map, KeyType = element, ValueType = set };
        var function = new BoltFfiFunctionDecl { Symbol = "test", ReturnType = BoltFfiType.Void };
        function.Parameters.Add(new() { Type = map });

        Check(true);
        set.InnerType = BoltFfiType.Void;
        Check(false);
        set.InnerType = BoltFfiType.Primitive(BoltFfiTypeKind.Custom);
        Check(false);
        set.InnerType = null;
        Check(false);
        set.InnerType = element;
        function.Parameters.Clear();
        function.ReturnType = map;
        Check(true);
        map.KeyType = null;
        Check(false);

        void Check(bool expected)
        {
            Assert.Equal(expected, BoltFfiCoexistence.CanBind(function));
            Assert.Equal(expected, InteropArbitrator.CanHypotheticallyBindUniFfi(function));
        }
    }

    [Fact]
    public void OnlyRealExportsRequireANativeSymbolAndExplicitResult()
    {
        var function = new BoltFfiFunctionDecl { ReturnType = BoltFfiType.Void };
        Assert.True(InteropArbitrator.CanHypotheticallyBindUniFfi(function));
        Assert.False(BoltFfiCoexistence.CanBind(function));
        function.Symbol = "test";
        function.ReturnType = null!;
        Assert.True(InteropArbitrator.CanHypotheticallyBindUniFfi(function));
        Assert.False(BoltFfiCoexistence.CanBind(function));
    }

    [Fact]
    public void UniFfiSetAloneStillDoesNotRecommendAMissingBoltExport()
    {
        var set = new UniFFIType { Kind = TypeKind.Set, InnerType = UniFFIType.Primitive(TypeKind.Int32) };
        Assert.False(InteropArbitrator.CanHypotheticallyBindBoltFfi(new FnMetadata { ReturnType = set }));
    }
}
