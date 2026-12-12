using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class TypeBindingTests
{
    private static GeneratorSettings Settings(string preference) =>
        new(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFIEnginePrefer"] = preference
        }).GlobalOptions);

    [Theory]
    [InlineData("Auto")]
    [InlineData("PreferUniFFI")]
    public void ConstantsAndStreamsAreMembersWhileCallbacksAreTypes(string preference)
    {
        var component = new ComponentInterface
        {
            Records = { new() { Name = "Version" }, new() { Name = "Events" } },
            CallbackInterfaces = { new() { Name = "Observer" } }
        };
        var version = new BoltFfiDecl
        {
            Kind = BoltFfiDeclKind.Constant, Constant = new() { Name = { Parts = { "version" } } }
        };
        var events = new BoltFfiDecl
        {
            Kind = BoltFfiDeclKind.Stream, Stream = new() { Name = { Parts = { "events" } } }
        };
        var callback = new BoltFfiDecl
        {
            Kind = BoltFfiDeclKind.Callback, Callback = new() { Name = { Parts = { "observer" } } }
        };
        var types = new TypeBindings(Settings(preference), (_, _) => Assert.Fail("Unexpected collision"));
        var (bolt, suppress, _) = types.ForSharedNamespace("demo", "Demo", component, [version, events, callback], [],
            sameDeclarationNamespace: true);
        if (preference == "Auto")
        {
            Assert.Equal([version, events, callback], bolt);
            Assert.Equal("Observer", Assert.Single(suppress!));
        }
        else
        {
            Assert.Equal([version, events], bolt);
            Assert.Null(suppress);
        }
    }

    [Theory]
    [InlineData("render", true, false)]
    [InlineData("render", false, true)]
    [InlineData("render_async", true, false)]
    public void PreferUniComparesExistingMethodsByTheirEmittedName(string name, bool async, bool keepBolt)
    {
        var component = new ComponentInterface
        {
            Records = { new() { Name = "RenderAsync" } },
            Functions = { new() { Name = name, IsAsync = async } }
        };
        var declarations = GeometryFixture.Bolt().Bindings.Native!.Decls;
        var types = new TypeBindings(Settings("PreferUniFFI"), (_, _) => Assert.Fail("Unexpected collision"));
        var plan = types.ForSharedNamespace("geometry_core", "Geo", component, declarations, [],
            sameDeclarationNamespace: true);
        Assert.Equal(keepBolt, plan.BoltFFI.Contains(declarations.Single(d => d.DeclName == "RenderAsync")));
    }

    [Theory]
    [InlineData("Auto", true, true)]
    [InlineData("PreferBoltFFI", true, true)]
    [InlineData("PreferUniFFI", false, false)]
    [InlineData("Error", true, false)]
    public void ReplanningRetainsOrderAndNeverEditsTheCachedList(string preference, bool keepPoint, bool paired)
    {
        var component = new ComponentInterface
        {
            Records = { new RecordMetadata { Name = "point" } },
            Enums = { new EnumMetadata { Name = "ShapeKind", Shape = EnumShape.Enum } }
        };
        var declarations = GeometryFixture.Bolt().Bindings.Native!.Decls;
        var original = declarations.ToArray();
        var collisions = new List<string>();
        var types = new TypeBindings(Settings(preference), (name, ns) => collisions.Add($"{ns}.{name}"));
        for (int run = 0; run < 2; run++)
        {
            var (bolt, suppress, _) = types.ForSharedNamespace("geometry_core", "Geo", component, declarations, [],
                sameDeclarationNamespace: true);
            Assert.Equal(original, declarations);
            Assert.Equal(paired, suppress != null);
            if (paired)
            {
                Assert.Contains("point", suppress!);
                Assert.DoesNotContain("ShapeKind", suppress!);
                suppress!.Clear();
            }
            if (preference == "Error")
            {
                Assert.Same(declarations, bolt);
                Assert.Equal(["Geo.Point", "Geo.ShapeKind"], collisions);
                collisions.Clear();
            }
            else
            {
                Assert.Empty(collisions);
                Assert.Equal(original.Where(d => d.DeclName != "ShapeKind" && (keepPoint || d.DeclName != "Point")), bolt);
            }
        }
    }
}
