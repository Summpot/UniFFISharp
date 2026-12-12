using System.Collections.Generic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public class BindingOutputTests
{
    private readonly Dictionary<string, string> sources = new();
    private readonly List<Diagnostic> diagnostics = new();
    private readonly ComponentInterface component = new()
    {
        CrateName = "geometry-core",
        Records = { new RecordMetadata
        {
            Name = "Point",
            Fields =
            {
                new FieldMetadata { Name = "x", Type = UniFFIType.Primitive(TypeKind.Float64) },
                new FieldMetadata { Name = "y", Type = UniFFIType.Primitive(TypeKind.Float64) }
            }
        } }
    };
    private readonly BoltFfiMetadataEnvelope envelope = GeometryFixture.Bolt();
    private string Uni => sources["UniFFIBindings.geometry_core.g.cs"];
    private string Bolt => sources["BoltFFIBindings.geometry_core.g.cs"];

    private void AddShape(EnumShape shape = EnumShape.Enum) => component.Enums.Add(new EnumMetadata
    {
        Name = "ShapeKind", Shape = shape,
        Variants = { new VariantMetadata { Name = "Circle" }, new VariantMetadata { Name = "Square" } }
    });

    private void Emit(string preference, string redirect = "", bool duplicate = false, string root = "Geometry.Core")
    {
        var settings = new GeneratorSettings(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFINamespace"] = root,
            ["build_property.BoltFFINamespace"] = redirect,
            ["build_property.UniFFIEnginePrefer"] = preference
        }).GlobalOptions);
        var output = new BindingOutput(settings, LanguageVersion.Default, UserSyntaxSnapshot.Empty, sources.Add, diagnostics.Add);
        var first = new ExtractedLibraryMetadata("geometry", "geometry_core.dll", [component], [envelope]);
        output.Emit(duplicate
            ? [first, new ExtractedLibraryMetadata("second", "second.dll", [component], [envelope])]
            : [first]);
        Assert.Equal(2, sources.Count);
        Assert.Equal(5, envelope.Bindings.Native!.Decls.Count);
        Assert.Equal("Point", component.Records[0].Name);
    }

    [Fact]
    public void PreferBoltKeepsUniConvertersAndUnrelatedMethods()
    {
        component.Records.Add(new RecordMetadata { Name = "NonCollidingUniFFIRecord" });
        component.Objects.Add(new ObjectMetadata { Name = "CanvasRenderer" });
        component.Objects.Add(new ObjectMetadata { Name = "OtherObject" });
        component.Functions.Add(new FnMetadata { Name = "create_point" });
        component.Functions.Add(new FnMetadata { Name = "only_uni" });
        Emit("PreferBoltFFI");

        Assert.Contains("public partial record struct Point", Bolt);
        Assert.Contains("public partial class CanvasRenderer", Bolt);
        Assert.Contains("public static Point CreatePoint", Bolt);
        Assert.DoesNotContain("public partial record struct Point", Uni);
        Assert.DoesNotContain("public partial class CanvasRenderer", Uni);
        Assert.DoesNotContain("public static void CreatePoint", Uni);
        Assert.Contains("FfiConverterTypePoint", Uni);
        Assert.Contains("public partial record struct NonCollidingUniFFIRecord", Uni);
        Assert.Contains("public partial class OtherObject", Uni);
        Assert.Contains("public static void OnlyUni", Uni);
        Assert.Equal(2, component.Functions.Count);
        Assert.Equal(2, component.Objects.Count);
    }

    [Fact]
    public void PreferUniDropsOnlyCollidingBoltTypes()
    {
        AddShape();
        Emit("PreferUniFFI");
        Assert.Contains("public partial record struct Point", Uni);
        Assert.Contains("public enum ShapeKind", Uni);
        Assert.DoesNotContain("public partial record struct Point", Bolt);
        Assert.DoesNotContain("public enum ShapeKind", Bolt);
        Assert.Contains("public partial class CanvasRenderer", Bolt);
        Assert.Contains("public static Point CreatePoint", Bolt);
        Assert.Empty(diagnostics);
        GeneratedBindings.Compile(Uni, Bolt);
    }

    [Fact]
    public void RedirectKeepsBothDeclarationsAndDeduplicatesEachEngineAcrossInputs()
    {
        Emit("Error", "Geometry.Core.Bolt", duplicate: true);
        Assert.Contains("namespace Geometry.Core", Uni);
        Assert.Contains("namespace Geometry.Core.Bolt", Bolt);
        Assert.Contains("public partial record struct Point", Uni);
        Assert.Contains("public partial record struct Point", Bolt);
        Assert.DoesNotContain("second", Bolt);
        Assert.Equal(2, sources.Count);
        Assert.Empty(diagnostics);
        GeneratedBindings.Compile(Uni, Bolt);
    }

    [Theory]
    [InlineData("global::Geometry.Core", "")]
    [InlineData("Geometry.Core", "global::Geometry.Core")]
    [InlineData("global::Geometry.Core", "Geometry.Core")]
    public void GlobalQualifierDoesNotSplitOneManagedNamespace(string root, string redirect)
    {
        Emit("PreferBoltFFI", redirect, root: root);
        Assert.Empty(diagnostics);
        Assert.Contains("namespace Geometry.Core;", Uni);
        Assert.Contains("namespace Geometry.Core", Bolt);
        Assert.DoesNotContain("public partial record struct Point", Uni);
        Assert.Contains("public partial record struct Point", Bolt);
        GeneratedBindings.Compile(Uni, Bolt);
    }

    [Fact]
    public void RedirectedBoltImportsTheNamespaceDeclaredByUniFfi()
    {
        Emit("Error", "Bindings.Bolt", root: "my_sdk");
        Assert.Empty(diagnostics);
        Assert.Contains("namespace MySdk;", Uni);
        Assert.Contains("namespace Bindings.Bolt", Bolt);
        GeneratedBindings.Compile(Uni, Bolt);
    }

    [Fact]
    public void ErrorReportsEachCollidingSymbolIncludingTheMethodsClass()
    {
        component.Records.Add(new RecordMetadata { Name = "GeometryCoreMethods" });
        Emit("Error");
        Assert.Collection(diagnostics,
            d => Assert.Contains("'Point'", d.GetMessage()),
            d => Assert.Contains("'GeometryCoreMethods'", d.GetMessage()));
        Assert.All(diagnostics, d =>
        {
            Assert.Equal("UFFI0020", d.Id);
            Assert.Equal(DiagnosticSeverity.Error, d.Severity);
            Assert.Contains("'Geometry.Core'", d.GetMessage());
        });
    }

    [Fact]
    public void UniOwnsFlatEnumAndItsOneBasedWireTagsEvenWhenBoltIsPreferred()
    {
        AddShape();
        Emit("PreferBoltFFI");
        Assert.DoesNotContain("public enum ShapeKind", Bolt);
        Assert.Contains("public enum ShapeKind", Uni);
        Assert.Contains("case ShapeKind.Circle: stream.WriteInt32(1);", Uni);
        Assert.Single(component.Enums);
        GeneratedBindings.Compile(Uni, Bolt);
    }

    [Fact]
    public void TaggedEnumKeepsBoltDeclarationAndUniConverter()
    {
        AddShape();
        component.Enums[0].Variants[0].Fields.Add(new FieldMetadata
        {
            Name = "radius", Type = UniFFIType.Primitive(TypeKind.Float64)
        });
        var shape = envelope.Bindings.Native!.Decls[1].Enum!;
        shape.IsCStyle = false;
        shape.Variants[0].PayloadFields.Add(new BoltFfiFieldDecl
        {
            Name = "radius", Type = BoltFfiType.Primitive(BoltFfiTypeKind.Float64)
        });
        Emit("PreferBoltFFI");
        Assert.Contains("public abstract partial record ShapeKind", Bolt);
        Assert.DoesNotContain("public abstract partial record ShapeKind", Uni);
        Assert.Contains("FfiConverterTypeShapeKind", Uni);
        GeneratedBindings.Compile(Uni, Bolt);
    }

    [Theory]
    [InlineData("Auto")]
    [InlineData("PreferUniFFI")]
    public void ErrorDecodersExtendTheUniExceptionHierarchy(string preference)
    {
        AddShape(EnumShape.ErrorFlat);
        Emit(preference);
        Assert.Contains("public partial class ShapeKind : UniffiException", Uni);
        Assert.Contains("internal static ShapeKind Decode(ref WireReader reader)", Bolt);
        Assert.DoesNotContain("class ShapeKind : UniffiException", Bolt);
    }
}
