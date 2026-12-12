using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using Xunit;
using TypeKind = UniFFISharp.Generator.Metadata.TypeKind;

namespace UniFFISharp.Tests;

public class UniFfiNamespaceTests
{
    [Theory]
    [InlineData("my_sdk", "MySdk", "MySdk.DataModel")]
    [InlineData("Client, data-model=shared_types", "Client", "Client.sharedTypes")]
    [InlineData("Client, data-model=global::shared_types", "Client", "SharedTypes")]
    [InlineData("Client, data-model=global::Data", "Client", "Data")]
    public void ExternalTypesAndConvertersUseTheEmittedNamespace(string config, string clientNs, string modelNs)
    {
        var model = new ComponentInterface
        {
            CrateName = "data-model",
            Records = { new RecordMetadata { Name = "item", Fields = {
                new FieldMetadata { Name = "id", Type = UniFFIType.Primitive(TypeKind.UInt32) }
            } } }
        };
        var client = new ComponentInterface
        {
            CrateName = "client",
            Records = { new RecordMetadata { Name = "order", Fields = {
                new FieldMetadata { Name = "item", Type = new UniFFIType
                {
                    Kind = TypeKind.Record, Name = "item", ModulePath = "data_model::api"
                } }
            } } }
        };

        var settings = new GeneratorSettings(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFINamespace"] = config
        }).GlobalOptions);
        var sources = new Dictionary<string, string>();
        var diagnostics = new List<Diagnostic>();
        var output = new BindingOutput(settings, LanguageVersion.Default, UserSyntaxSnapshot.Empty, sources.Add, diagnostics.Add);
        output.Emit([new ExtractedLibraryMetadata("client", "client.dll", [client, model], [])]);

        Assert.Empty(diagnostics);
        Assert.Equal(2, sources.Count);
        var clientSource = sources["UniFFIBindings.client.g.cs"];
        Assert.Contains($"namespace {modelNs};", sources["UniFFIBindings.data_model.g.cs"]);
        Assert.Contains($"namespace {clientNs};", clientSource);
        var assembly = GeneratedBindings.Compile(sources.Values.ToArray());
        var itemType = assembly.GetType($"{modelNs}.Item", true);
        Assert.Equal(itemType, assembly.GetType($"{clientNs}.Order", true)!.GetProperty("Item")!.PropertyType);
        Assert.Contains($"{modelNs}.FfiConverterTypeItem", clientSource);
    }
}
