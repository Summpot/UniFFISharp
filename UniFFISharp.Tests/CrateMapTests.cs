using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class CrateMapTests
{
    [Fact]
    public void FirstNonEmptyComponentIsRootAndAliasesResolveToTheSameOwner()
    {
        var root = new ComponentInterface
        {
            CrateName = "geo-core",
            Records = { new RecordMetadata { Name = "map_point" } }
        };
        var colors = new ComponentInterface
        {
            CrateName = "colors",
            Enums = { new EnumMetadata { Name = "color_error", Shape = EnumShape.ErrorComplex } },
            Functions = { new FnMetadata { Name = "get_rgb" } }
        };
        var crates = new CrateMap([new ComponentInterface(), root, colors],
            new NamespaceConfig("Geo,colors=global::Graphics.Color"));
        Assert.Same(root, crates.Find("GEO_CORE"));
        Assert.True(crates.IsRoot("geo_core"));
        Assert.False(crates.IsRoot("colors"));
        Assert.Equal("Geo", crates.Resolve("Geo-Core"));
        Assert.Equal("Geo.OtherCrate", crates.Resolve("other-crate"));
        Assert.Equal(["Graphics.Color"], crates.Imports("global::Geo"));
        Assert.Equal(["Geo"], crates.Imports("Graphics.Color"));
        Assert.Contains("color_error", crates.ErrorEnums);
        Assert.Contains("ColorError", crates.ErrorEnums);

        var names = crates.TypeNamespaces("Local", []);
        Assert.Equal("Geo", names["MAP_POINT"]);
        Assert.Equal("Geo", names["MapPoint"]);
        Assert.Equal("Graphics.Color", names["GetRgb"]);
        var point = new BoltFfiDecl
        {
            Kind = BoltFfiDeclKind.Record,
            Record = new BoltFfiRecordDecl { Name = new() { Parts = { "map", "point" } } }
        };
        Assert.Equal("Local", crates.TypeNamespaces("Local", [point])["MapPoint"]);
        Assert.Equal("Geo", names["MapPoint"]);

        var library = new BoltFfiMetadataEnvelope
        {
            Package = new() { Name = new() { Parts = { "all" } } },
            Bindings = new() { Native = new() { Decls = { point } } }
        };
        var routed = Assert.Single(crates.Route([library]));
        Assert.Equal("geo_core", routed.Package.PackageName);
        Assert.Same(point, Assert.Single(routed.Bindings.Native!.Decls));
        Assert.Equal("all", library.Package.PackageName);
    }

    [Fact]
    public void ALocalDeclarationOwnsItsSpellingWhileExternalCratesKeepTheConfiguredNamespace()
    {
        var component = new ComponentInterface
        {
            CrateName = "test-app",
            Records = { new RecordMetadata { Name = "item" } }
        };
        var crates = new CrateMap([component], new NamespaceConfig("my_sdk, other=global::external_types"));
        Assert.Equal("my_sdk", crates.Resolve("test_app"));
        Assert.Equal("MySdk", crates.ResolveReference("test_app"));
        Assert.Equal("external_types", crates.ResolveReference("other"));
        Assert.Equal("MySdk", crates.TypeNamespaces("Bolt", [])["item"]);
        Assert.Equal(["MySdk"], crates.Imports("Bolt"));
    }

    [Fact]
    public void StandaloneBoltLibrariesBypassAggregateFiltering()
    {
        var crates = new CrateMap([], new NamespaceConfig("App"));
        var library = new BoltFfiMetadataEnvelope();
        Assert.Same(library, Assert.Single(crates.Route([library])));
        Assert.True(crates.IsRoot("anything"));
    }
}
