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
}
