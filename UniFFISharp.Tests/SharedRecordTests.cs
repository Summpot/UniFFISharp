using System.Collections.Generic;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class SharedRecordTests
{
    // Only BoltFFI exports Packet, which carries a shared Card both
    // individually and in a list. Unused deliberately has incompatible fields.
    private const string Records = """
        {"magic":"boltffi.bindings","package":{"name":"cards"},"bindings":{"Native":{"decls":[
          {"Record":{"$layout":{"id":0,"name":"tag","fields":[{"key":"id","ty":{"Primitive":"I32"}}]}}},
          {"Record":{"Encoded":{"id":1,"name":"card","fields":[
            {"key":"title","ty":"String"},{"key":"tag","ty":{"Record":0}}]}}},
          {"Record":{"Encoded":{"id":2,"name":"packet","fields":[
            {"key":"one","ty":{"Record":1}},{"key":"many","ty":{"Sequence":{"Record":1}}}]}}},
          {"Record":{"Encoded":{"id":3,"name":"unused","fields":[{"key":"ignored","ty":"String"}]}}}
        ]}}}
        """;

    [Theory]
    [InlineData("PreferUniFFI", "Demo", "Demo", false)]
    [InlineData("PreferUniFFI", "my_sdk", "MySdk", false)]
    [InlineData("PreferBoltFFI", "Demo", "Demo", false)]
    [InlineData("Auto", "Demo", "Demo", false)]
    [InlineData("PreferUniFFI", "Demo", "Demo", true)]
    public void SharedRecordsKeepBothWireFormats(string preference, string ns, string owner, bool directTag)
    {
        var component = new ComponentInterface
        {
            CrateName = "cards",
            Records =
            {
                new() { Name = "Tag", Fields = { new() { Name = "id", Type = UniFFIType.Primitive(TypeKind.Int32) } } },
                new() { Name = "Card", Fields =
                {
                    // The two protocols deliberately declare the fields in opposite orders.
                    new() { Name = "tag", Type = new UniFFIType { Kind = TypeKind.Record, Name = "Tag" } },
                    new() { Name = "title", Type = UniFFIType.Primitive(TypeKind.String) }
                } },
                new() { Name = "Unused" }
            }
        };
        string metadata = Records.Replace("$layout", directTag ? "Direct" : "Encoded");
        var envelope = BoltFfiMetadataEnvelope.Parse(metadata)!;
        var (uni, bolt) = Generate(component, envelope, ns, preference);
        Assert.Equal(preference == "PreferUniFFI", uni.Contains("public partial record struct Card("));
        Assert.Equal(preference != "PreferUniFFI", bolt.Contains("public partial record struct Card("));
        Assert.Equal(4, envelope.Bindings.Native!.Decls.Count);
        Assert.DoesNotContain("__BoltFfiCodecUnused", bolt);
        if (directTag) Assert.Contains("reader.ReadUnmanaged<Tag>()", bolt);

        var compiled = GeneratedBindings.Compile(uni, bolt, $$"""
            using System;
            using UniFFISharp.BoltFfi;
            using UniFFISharp.Streams;
            using {{owner}};
            public static class Check
            {
                public static unsafe byte[] Run()
                {
                    var card = new Card(Title: "A", Tag: new Tag(42));
                    var packet = new {{ns}}.Packet(card, new() { card });
                    var heap = new WireWriter();
                    packet.Encode(heap);
                    var stack = new ValueWireWriter(stackalloc byte[4]);
                    try
                    {
                        packet.Encode(ref stack);
                        if (!stack.WrittenSpan.SequenceEqual(heap.WrittenSpan)) throw new Exception("Writer mismatch");
                        var reader = new WireReader(stack.WrittenSpan);
                        var decoded = {{ns}}.Packet.Decode(ref reader);
                        if (decoded.One != card || decoded.Many.Count != 1 || decoded.Many[0] != card ||
                            reader.Position != reader.Length) throw new Exception("Decode");
                    }
                    finally { stack.Dispose(); }

                    var bytes = new byte[FfiConverterTypeCard.INSTANCE.AllocationSize(card)];
                    fixed (byte* data = bytes)
                    {
                        var stream = new BigEndianStream(data, bytes.Length);
                        FfiConverterTypeCard.INSTANCE.Write(card, ref stream);
                        var input = new BigEndianStream(data, bytes.Length);
                        if (FfiConverterTypeCard.INSTANCE.Read(ref input) != card) throw new Exception("UniFFI");
                    }
                    return [.. bytes, .. heap.WrittenSpan];
                }
            }
            """);
        var result = (byte[])compiled.GetType("Check")!.GetMethod("Run")!.Invoke(null, null)!;
        byte[] uniCard = [0, 0, 0, 42, 0, 0, 0, 1, 65];
        byte[] boltCard = [1, 0, 0, 0, 65, 42, 0, 0, 0];
        Assert.Equal<byte>([.. uniCard, .. boltCard, 1, 0, 0, 0, .. boltCard], result);
    }

    [Fact]
    public void RecursiveListReferencesTheSameCodec()
    {
        var component = new ComponentInterface
        {
            CrateName = "cards",
            Records =
            {
                new() { Name = "Node", Fields =
                {
                    new() { Name = "children", Type = new UniFFIType
                    {
                        Kind = TypeKind.Sequence,
                        InnerType = new UniFFIType { Kind = TypeKind.Record, Name = "Node" }
                    } }
                } }
            }
        };
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"cards"},"bindings":{"Native":{"decls":[
              {"Record":{"Encoded":{"id":0,"name":"node","fields":[
                {"key":"children","ty":{"Sequence":{"Record":0}}}]}}},
              {"Record":{"Encoded":{"id":1,"name":"tree","fields":[{"key":"root","ty":{"Record":0}}]}}}
            ]}}}
            """)!;
        var (uni, bolt) = Generate(component, envelope, "Demo", "PreferUniFFI");
        var compiled = GeneratedBindings.Compile(uni, bolt, """
            using UniFFISharp.BoltFfi;
            using Demo;
            public static class Check
            {
                public static int Run()
                {
                    var leaf = new Node(new());
                    var writer = new WireWriter();
                    new Tree(new Node(new() { leaf, leaf })).Encode(writer);
                    var reader = new WireReader(writer.WrittenSpan);
                    var tree = Tree.Decode(ref reader);
                    if (reader.Position != 12 || reader.Length != 12) throw new System.Exception("Wire size");
                    return tree.Root.Children.Count;
                }
            }
            """);
        Assert.Equal(2, compiled.GetType("Check")!.GetMethod("Run")!.Invoke(null, null));
    }

    private static (string Uni, string Bolt) Generate(ComponentInterface component, BoltFfiMetadataEnvelope envelope,
        string ns, string preference)
    {
        var input = new ExtractedLibraryMetadata("cards", "cards.dll", [component], [envelope]);
        var settings = new GeneratorSettings(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFINamespace"] = ns,
            ["build_property.UniFFIEnginePrefer"] = preference
        }).GlobalOptions);
        var sources = new Dictionary<string, string>();
        var output = new BindingOutput(settings, LanguageVersion.Default, UserSyntaxSnapshot.Empty,
            sources.Add, diagnostic => Assert.Fail(diagnostic.ToString()));
        output.Emit([input]);

        return (sources["UniFFIBindings.cards.g.cs"], sources["BoltFFIBindings.cards.g.cs"]);
    }
}
