using System;
using UniFFISharp.BoltFfi;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiBuiltinTests
{
    [Fact]
    public void GeneratedScalarsOptionsAndListsRoundTripThroughBothWriters()
    {
        (string Tag, object Value)[] cases =
        [
            ("Bool", true), ("I8", (sbyte)-2), ("U8", (byte)250),
            ("I16", (short)-1000), ("U16", (ushort)60000), ("I32", -4000), ("U32", 4_000_001u),
            ("I64", -500_000_000L), ("U64", 8_000_000_000UL), ("F32", -1.25f), ("F64", 1.5d),
            ("String", "xλ"), ("Bytes", new byte[] { 1, 2, 3 }), ("Duration", TimeSpan.FromTicks(123)),
            ("DateTime", DateTimeOffset.UnixEpoch.AddMinutes(20)),
            ("Guid", new Guid("00112233-4455-6677-8899-aabbccddeeff")), ("Uri", new Uri("https://example.org/"))
        ];
        var record = new BoltFfiRecordDecl { Name = new() { Parts = { "payload" } } };
        var bytes = new WireWriter();
        foreach (var (tag, value) in cases)
        {
            var type = BoltFfiType.ParsePrimitive(tag);
            record.Fields.Add(new() { Name = "v_" + tag, Type = type });
            record.Fields.Add(new() { Name = "opt_" + tag, Type = new() { Kind = BoltFfiTypeKind.Option, InnerType = type } });
            record.Fields.Add(new() { Name = "many_" + tag, Type = new() { Kind = BoltFfiTypeKind.Sequence, InnerType = type } });
            var write = typeof(WireWriter).GetMethod("Write" + tag)!;
            write.Invoke(bytes, [value]);
            bytes.WriteBool(true);
            write.Invoke(bytes, [value]);
            bytes.WriteU32(1);
            write.Invoke(bytes, [value]);
        }
        var envelope = new BoltFfiMetadataEnvelope
        {
            Bindings = new() { Native = new() { Decls = { new() { Kind = BoltFfiDeclKind.Record, Record = record } } } }
        };
        string source = BoltFfiCodeGenerator.Generate(envelope, "builtins.dll", "Builtins");
        Assert.DoesNotContain("ReadUnmanagedList<bool>", source);
        Assert.Contains("ReadUnmanagedList<ulong>", source);
        Assert.Contains("ReadStringList()", source);
        var assembly = GeneratedBindings.Compile(source, """
            using Builtins;
            using UniFFISharp.BoltFfi;
            public static class Probe
            {
                public static byte[][] RoundTrip(byte[] data)
                {
                    var reader = new WireReader(data);
                    var value = Payload.Decode(ref reader);
                    if (reader.Position != data.Length) throw new System.InvalidOperationException();
                    var heap = new WireWriter();
                    var stack = new ValueWireWriter(stackalloc byte[8]);
                    try
                    {
                        value.Encode(heap);
                        value.Encode(ref stack);
                        return new[] { heap.ToArray(), stack.ToArray() };
                    }
                    finally
                    {
                        stack.Dispose();
                    }
                }
            }
            """);
        var payload = assembly.GetType("Builtins.Payload", true)!;
        foreach (var (tag, value) in cases)
            Assert.Equal(value.GetType(), payload.GetProperty("V" + tag)!.PropertyType);
        byte[] expected = bytes.ToArray();
        var probe = assembly.GetType("Probe", true)!.GetMethod("RoundTrip")!;
        var result = (byte[][])probe.Invoke(null, [expected])!;
        Assert.Equal(expected, result[0]);
        Assert.Equal(expected, result[1]);
    }
}
