using System;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiAllocationTests
{
    // A converter can report a large encoded size without allocating a large object.
    private static readonly Func<string, int, int> Size = Compile();

    [Theory]
    [InlineData("record", 4)]
    [InlineData("enum", 4)]
    [InlineData("error", 4)]
    public void SizeIncludesThePrefixWithoutWrapping(string scenario, int prefix)
    {
        int largest = int.MaxValue - prefix;
        Assert.Equal(prefix, Size(scenario, 0));
        Assert.Equal(int.MaxValue, Size(scenario, largest));
        Assert.Throws<OverflowException>(() => Size(scenario, largest + 1));
    }

    private static Func<string, int, int> Compile()
    {
        var blob = new UniFFIType { Kind = TypeKind.Custom, Name = "blob" };
        var payload = new FieldMetadata { Name = "data", Type = blob };
        var variant = new VariantMetadata { Name = "item", Fields = { payload } };
        var model = new ComponentInterface
        {
            CrateName = "sample", Namespace = "Sample",
            Records =
            {
                new() { Name = "packet", Fields = { new() { Name = "id", Type = UniFFIType.Primitive(TypeKind.Int32) }, payload } }
            },
            Enums =
            {
                new() { Name = "event", Variants = { variant } },
                new() { Name = "failure", Shape = EnumShape.ErrorComplex, Variants = { variant } }
            }
        };

        var assembly = GeneratedBindings.Compile(CodeGenerator.Generate(model, "sample.dll"), """
            using System;
            using UniFFISharp.Streams;
            namespace Sample;
            public record Blob(int Bytes);
            internal sealed class FfiConverterTypeBlob
            {
                public static readonly FfiConverterTypeBlob INSTANCE = new();
                public int AllocationSize(Blob value) => value.Bytes;
                public Blob Read(ref BigEndianStream stream) => throw new NotSupportedException();
                public void Write(Blob value, ref BigEndianStream stream) => throw new NotSupportedException();
            }
            public static class Probe
            {
                public static int Measure(string scenario, int bytes)
                {
                    var blob = new Blob(bytes);
                    return scenario switch
                    {
                        "record" => FfiConverterTypePacket.INSTANCE.AllocationSize(new Packet(1, blob)),
                        "enum" => FfiConverterTypeEvent.INSTANCE.AllocationSize(new Event.Item(blob)),
                        "error" => FfiConverterTypeFailure.INSTANCE.AllocationSize(new Failure.Item(blob)),
                        _ => throw new ArgumentException()
                    };
                }
            }
            """);
        return assembly.GetType("Sample.Probe")!.GetMethod("Measure")!.CreateDelegate<Func<string, int, int>>();
    }
}
