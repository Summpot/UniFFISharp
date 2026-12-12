using System;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class FieldOrderTests
{
    private static ComponentInterface UniModel(EnumShape shape) => new()
    {
        CrateName = "demo", Namespace = "Demo",
        Enums = { new EnumMetadata
        {
            Name = "Event", Shape = shape,
            Variants = { new VariantMetadata
            {
                Name = "Pair",
                Fields =
                {
                    new() { Name = "first", Type = UniFFIType.Primitive(TypeKind.Int32), DefaultValue = "7" },
                    new() { Name = "second", Type = UniFFIType.Primitive(TypeKind.Int32) }
                }
            } }
        } }
    };

    private static BoltFfiMetadataEnvelope BoltModel(bool error)
    {
        var type = BoltFfiType.Primitive(BoltFfiTypeKind.Int32);
        var decl = new BoltFfiEnumDecl
        {
            Name = new() { Parts = { "event" } }, IsError = error,
            Variants = { new BoltFfiEnumVariant
            {
                Name = "Pair",
                PayloadFields =
                {
                    new() { Name = "first", Type = type, DefaultValue = "7" },
                    new() { Name = "second", Type = type }
                }
            } }
        };
        return new BoltFfiMetadataEnvelope
        {
            Package = new() { Name = new() { Parts = { "demo" } } },
            Bindings = new() { Native = new() { Decls = { new() { Kind = BoltFfiDeclKind.Enum, Enum = decl } } } }
        };
    }

    private static int[] Run(params string[] sources)
    {
        var assembly = GeneratedBindings.Compile(sources);
        return (int[])assembly.GetType("Probe", true)!.GetMethod("Read")!.Invoke(null, null)!;
    }

    [Theory]
    [InlineData(EnumShape.Enum)]
    [InlineData(EnumShape.ErrorComplex)]
    public void UniFieldsUseWireOrderEvenWhenARequiredParameterComesLast(EnumShape shape)
    {
        string source = CodeGenerator.Generate(UniModel(shape), "demo.dll");
        Assert.Contains("Pair(int Second, int First = 7)", source);
        int[] values = Run(source, """
            using Demo;
            using UniFFISharp.Streams;

            public static class Probe
            {
                public static unsafe int[] Read()
                {
                    byte* data = stackalloc byte[12] { 0,0,0,1, 0,0,0,11, 0,0,0,22 };
                    var stream = new BigEndianStream(data, 12);
                    var value = (Event.Pair)FfiConverterTypeEvent.INSTANCE.Read(ref stream);
                    stream.Position = 0;
                    FfiConverterTypeEvent.INSTANCE.Write(value, ref stream);
                    return [value.First, value.Second, data[3], data[7], data[11]];
                }
            }
            """);
        Assert.Equal(new[] { 11, 22, 1, 11, 22 }, values);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoltFieldsUseWireOrderEvenWhenARequiredParameterComesLast(bool error)
    {
        var envelope = BoltModel(error);
        string source = BoltFfiCodeGenerator.Generate(envelope, "demo.dll", "Demo");
        Assert.Contains(error ? "Pair(int second, int first = 7)" : "Pair(int Second, int First = 7)", source);
        int[] values = Run(source, """
            using Demo;
            using UniFFISharp.BoltFfi;

            public static class Probe
            {
                public static int[] Read()
                {
                    var reader = new WireReader(new byte[] { 0,0,0,0, 11,0,0,0, 22,0,0,0 });
                    var value = (Event.Pair)Event.Decode(ref reader);
                    var writer = new ValueWireWriter(stackalloc byte[12]);
                    value.Encode(ref writer);
                    var bytes = writer.WrittenSpan;
                    return [value.First, value.Second, bytes[0], bytes[4], bytes[8]];
                }
            }
            """);
        Assert.Equal(new[] { 11, 22, 0, 11, 22 }, values);
    }

    [Fact]
    public void WhitespaceWithoutAnEmittedDefaultIsARequiredField()
    {
        var envelope = BoltModel(false);
        var decls = envelope.Bindings.Native!.Decls;
        var fields = decls[0].Enum!.Variants[0].PayloadFields;
        fields[1].DefaultValue = "  ";
        decls.Add(new()
        {
            Kind = BoltFfiDeclKind.Record,
            Record = new() { Name = new() { Parts = { "row" } }, Fields = fields }
        });
        string source = BoltFfiCodeGenerator.Generate(envelope, "demo.dll", "Demo");
        int[] values = Run(source, """
            using Demo;
            using UniFFISharp.BoltFfi;

            public static class Probe
            {
                public static int[] Read()
                {
                    var reader = new WireReader(new byte[] { 0,0,0,0, 11,0,0,0, 22,0,0,0, 33,0,0,0, 44,0,0,0 });
                    var pair = (Event.Pair)Event.Decode(ref reader);
                    var row = Row.Decode(ref reader);
                    return [pair.First, pair.Second, row.First, row.Second, new Row(2).First, new Event.Pair(2).First];
                }
            }
            """);
        Assert.Equal(new[] { 11, 22, 33, 44, 7, 7 }, values);
    }

    [Fact]
    public void NativeUnionDecoderBindsArgumentsByNameWithoutReorderingReads()
    {
        string source = BoltFfiCodeGenerator.Generate(BoltModel(false), "demo.dll", "Demo",
            options: new CodeGeneratorOptions { UseNativeUnions = true });
        Assert.Contains("new Event(new Pair(First: reader.ReadI32(), Second: reader.ReadI32()))", source);
    }

    [Fact]
    public void BoltExtensionUsesTheUniExceptionConstructor()
    {
        string uni = CodeGenerator.Generate(UniModel(EnumShape.ErrorComplex), "demo.dll");
        string bolt = BoltFfiCodeGenerator.Generate(BoltModel(true), "demo.dll", "Demo",
            uniffiDefinedErrorEnums: new(StringComparer.OrdinalIgnoreCase) { "Event" });
        var values = Run(uni, bolt, """
            using Demo;
            using UniFFISharp.BoltFfi;

            public static class Probe
            {
                public static int[] Read()
                {
                    var reader = new WireReader(new byte[] { 0,0,0,0, 11,0,0,0, 22,0,0,0 });
                    var value = (Event.Pair)Event.Decode(ref reader);
                    return [value.First, value.Second];
                }
            }
            """);
        Assert.Equal(new[] { 11, 22 }, values);
    }
}
