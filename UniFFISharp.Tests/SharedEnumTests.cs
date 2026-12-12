using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class SharedEnumTests
{
    // Mark has a non-sequential tag, a nested record and two integers in
    // the reverse of their UniFFI order. Only the BoltFFI packet uses Expr.
    private const string Packet = """
        {"magic":"boltffi.bindings","package":{"name":"expressions"},"bindings":{"Native":{"decls":[
          {"Record":{"Encoded":{"id":0,"name":"badge","fields":[{"key":"rank","ty":{"Primitive":"I32"}}]}}},
          {"Enum":{"Data":{"id":0,"name":"expr","variants":[
            {"name":"zero","tag":4},
            {"name":"mark","tag":9,"fields":[
              {"key":"left","ty":{"Primitive":"I32"}},{"key":"right","ty":{"Primitive":"I32"}},
              {"key":"badge","ty":{"Record":0}}]}
          ]}}},
          {"Record":{"Encoded":{"id":1,"name":"packet","fields":[
            {"key":"current","ty":{"Enum":0}},{"key":"choices","ty":{"Sequence":{"Enum":0}}},
            {"key":"maybe","ty":{"Option":{"Enum":0}}}]}}}
        ]}}}
        """;

    [Theory]
    [InlineData("Demo", "Demo")]
    [InlineData("my_sdk", "MySdk")]
    public void SharedEnumHasIndependentTagsAndFieldOrder(string ns, string owner)
    {
        var integer = UniFFIType.Primitive(TypeKind.Int32);
        var component = new ComponentInterface
        {
            CrateName = "expressions",
            Records = { new() { Name = "Badge", Fields = { new() { Name = "rank", Type = integer } } } },
            Enums =
            {
                new() { Name = "Expr", Variants =
                {
                    new() { Name = "Zero" },
                    new() { Name = "Mark", Fields =
                    {
                        new() { Name = "right", Type = integer },
                        new() { Name = "left", Type = integer },
                        new() { Name = "badge", Type = new() { Kind = TypeKind.Record, Name = "Badge" } }
                    } }
                } }
            }
        };
        var envelope = BoltFfiMetadataEnvelope.Parse(Packet)!;
        var (uni, bolt) = SharedDataFixture.Generate(component, envelope, ns, "PreferUniFFI");
        Assert.Contains("public abstract partial record Expr", uni);
        Assert.DoesNotContain("public abstract partial record Expr", bolt);
        var compiled = GeneratedBindings.Compile(uni, bolt, $$"""
            using System;
            using UniFFISharp.BoltFfi;
            using UniFFISharp.Streams;
            using {{owner}};
            public static class Check
            {
                public static unsafe byte[] Run()
                {
                    var mark = new Expr.Mark(Left: 11, Right: 22, Badge: new Badge(33));
                    var packet = new {{ns}}.Packet(mark, new() { new Expr.Zero(), mark }, mark);
                    var heap = new WireWriter();
                    packet.Encode(heap);
                    var stack = new ValueWireWriter(stackalloc byte[8]);
                    try
                    {
                        packet.Encode(ref stack);
                        if (!stack.WrittenSpan.SequenceEqual(heap.WrittenSpan)) throw new Exception("Writer mismatch");
                        var reader = new WireReader(stack.WrittenSpan);
                        var decoded = {{ns}}.Packet.Decode(ref reader);
                        if (decoded.Current != mark || decoded.Choices is not [Expr.Zero, Expr.Mark other] ||
                            other != mark || decoded.Maybe != mark || reader.Position != reader.Length)
                            throw new Exception("Decode");
                    }
                    finally { stack.Dispose(); }

                    var converter = FfiConverterTypeExpr.INSTANCE;
                    var bytes = new byte[converter.AllocationSize(mark)];
                    fixed (byte* data = bytes)
                    {
                        var stream = new BigEndianStream(data, bytes.Length);
                        converter.Write(mark, ref stream);
                        var input = new BigEndianStream(data, bytes.Length);
                        if (converter.Read(ref input) != mark) throw new Exception("UniFFI");
                    }
                    return [.. bytes, .. heap.WrittenSpan];
                }
            }
            """);
        var result = (byte[])compiled.GetType("Check")!.GetMethod("Run")!.Invoke(null, null)!;
        byte[] uniMark = [0, 0, 0, 2, 0, 0, 0, 22, 0, 0, 0, 11, 0, 0, 0, 33];
        byte[] boltMark = [9, 0, 0, 0, 11, 0, 0, 0, 22, 0, 0, 0, 33, 0, 0, 0];
        Assert.Equal<byte>([.. uniMark, .. boltMark, 2, 0, 0, 0, 4, 0, 0, 0, .. boltMark, 1, .. boltMark], result);
    }
}
