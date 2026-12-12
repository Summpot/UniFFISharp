using System.Reflection;
using UniFFISharp.Exceptions;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiCollectionTests
{
    [Fact]
    public void CountValidationPrecedesAllocationAndAllowsZeroWidthRecords()
    {
        var number = UniFFIType.Primitive(TypeKind.Int32);
        var boolean = UniFFIType.Primitive(TypeKind.Boolean);
        var empty = new UniFFIType { Kind = TypeKind.Record, Name = "Empty" };
        var component = new ComponentInterface
        {
            CrateName = "demo", Namespace = "Demo",
            Records = { new RecordMetadata { Name = "Empty" } },
            Functions =
            {
                new FnMetadata { Name = "flags", ReturnType = new() { Kind = TypeKind.Sequence, InnerType = boolean } },
                new FnMetadata { Name = "values", ReturnType = new() { Kind = TypeKind.Set, InnerType = number } },
                new FnMetadata { Name = "map", ReturnType = new() { Kind = TypeKind.Map, KeyType = number, ValueType = boolean } },
                new FnMetadata { Name = "empty_items", ReturnType = new() { Kind = TypeKind.Sequence, InnerType = empty } }
            }
        };
        var source = CodeGenerator.Generate(component, "demo.dll");
        var assembly = GeneratedBindings.Compile(source, """
            using Demo;
            using UniFFISharp.Streams;

            public static class Probe
            {
                public static unsafe int Read(string collection, int count, int remaining)
                {
                    byte* bytes = stackalloc byte[9] { 0,0,0,0,0,0,0,0,0 };
                    var stream = new BigEndianStream(bytes, 4 + remaining);
                    stream.WriteInt32(count);
                    stream.Position = 0;
                    switch (collection)
                    {
                        case "sequence": return FfiConverterSequenceBoolean.INSTANCE.Read(ref stream).Count;
                        case "set": return FfiConverterSetInt32.INSTANCE.Read(ref stream).Count;
                        case "map": return FfiConverterMapInt32_Boolean.INSTANCE.Read(ref stream).Count;
                        default: return FfiConverterSequenceEmpty.INSTANCE.Read(ref stream).Count;
                    }
                }
            }
            """);
        var read = assembly.GetType("Probe", true)!.GetMethod("Read")!;
        int Read(string name, int count, int remaining) => (int)read.Invoke(null, [name, count, remaining])!;
        void Reject(string name, int count, int remaining)
        {
            var ex = Assert.Throws<TargetInvocationException>(() => Read(name, count, remaining));
            var cause = Assert.IsType<UniffiException>(ex.InnerException);
            Assert.Contains((name == "empty" ? "sequence" : name) + " count", cause.Message);
        }

        foreach (var (name, width) in new[] { ("sequence", 1), ("set", 4), ("map", 5) })
        {
            Assert.Equal(0, Read(name, 0, 0));
            Assert.Equal(1, Read(name, 1, width));
            Reject(name, -1, 0);
            Reject(name, 1, width - 1);
            Reject(name, int.MaxValue, width);
        }
        Assert.Equal(3, Read("empty", 3, 0));
        Reject("empty", -1, 0);
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 13)]
    public void MixedMapsCountTheActualKeyWidthAndOneOptionalTag(bool wide, int bytes)
    {
        var empty = new UniFFIType { Kind = TypeKind.Record, Name = "Empty" };
        var option = new UniFFIType { Kind = TypeKind.Option, InnerType = UniFFIType.Primitive(TypeKind.Boolean) };
        UniFFIType Map(UniFFIType key) => new() { Kind = TypeKind.Map, KeyType = key, ValueType = option };
        var component = new ComponentInterface
        {
            CrateName = "demo", Namespace = "Demo", Records = { new() { Name = "Empty" } },
            Functions =
            {
                new() { Name = "empty_keys", ReturnType = Map(empty) },
                new() { Name = "wide_keys", ReturnType = Map(UniFFIType.Primitive(TypeKind.Int64)) }
            }
        };
        var assembly = GeneratedBindings.Compile(CodeGenerator.Generate(component, "demo.dll"), """
            using Demo;
            using UniFFISharp.Streams;
            public static class Probe
            {
                public static unsafe long Run(bool wide, bool truncate)
                {
                    byte* bytes = stackalloc byte[13];
                    var output = new BigEndianStream(bytes, 13);
                    var large = FfiConverterMapInt64_OptionalBoolean.INSTANCE;
                    var empty = FfiConverterMapEmpty_OptionalBoolean.INSTANCE;
                    if (wide) large.Write(new() { [12] = null }, ref output);
                    else empty.Write(new() { [new Empty()] = null }, ref output);
                    var input = new BigEndianStream(bytes, output.Position - (truncate ? 1 : 0));
                    var result = wide ? large.Read(ref input)[12] : empty.Read(ref input)[new Empty()];
                    return input.HasRemaining() || result != null ? -1 : input.Position;
                }
            }
            """);
        var run = assembly.GetType("Probe")!.GetMethod("Run")!.CreateDelegate<System.Func<bool, bool, long>>();
        Assert.Equal(bytes, run(wide, false));
        var error = Assert.Throws<UniffiException>(() => run(wide, true));
        Assert.Contains("map count", error.Message);
    }
}
