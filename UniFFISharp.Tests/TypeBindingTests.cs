using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class TypeBindingTests
{
    [Theory]
    [InlineData("Auto", true, true)]
    [InlineData("PreferBoltFFI", true, true)]
    [InlineData("PreferUniFFI", false, false)]
    [InlineData("Error", true, false)]
    public void ReplanningRetainsOrderAndNeverEditsTheCachedList(string preference, bool keepPoint, bool paired)
    {
        var settings = new GeneratorSettings(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFIEnginePrefer"] = preference
        }).GlobalOptions);
        var component = new ComponentInterface
        {
            Records = { new RecordMetadata { Name = "point" } },
            Enums = { new EnumMetadata { Name = "ShapeKind", Shape = EnumShape.Enum } }
        };
        var declarations = GeometryFixture.Bolt().Bindings.Native!.Decls;
        var original = declarations.ToArray();
        var collisions = new List<string>();
        var types = new TypeBindings(settings, (name, ns) => collisions.Add($"{ns}.{name}"));
        for (int run = 0; run < 2; run++)
        {
            var (bolt, suppress) = types.ForSharedNamespace("geometry_core", "Geo", component, declarations, []);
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
