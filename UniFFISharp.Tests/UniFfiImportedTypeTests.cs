using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiImportedTypeTests
{
    private readonly ComponentInterface local = new() { CrateName = "client", Namespace = "Client" };
    private readonly ComponentInterface imported = new() { CrateName = "data_model", Namespace = "Data" };

    private object? Run(string probe)
    {
        string Resolve(string crate) => crate == imported.CrateName ? imported.Namespace : local.Namespace;
        var assembly = GeneratedBindings.Compile(
            CodeGenerator.Generate(local, "test.dll", Resolve),
            CodeGenerator.Generate(imported, "test.dll", Resolve), probe);
        return assembly.GetType("Probe")!.GetMethod("Run")!.Invoke(null, null);
    }

    [Fact]
    public void ImportedRecordUsesItsOwnSizeDespiteALocalNameCollision()
    {
        var here = new UniFFIType { Kind = TypeKind.Record, Name = "item", ModulePath = "client::api" };
        var there = new UniFFIType { Kind = TypeKind.Record, Name = "item", ModulePath = "data-model::api" };
        local.Records.Add(new() { Name = "item", Fields = { new() { Name = "code", Type = UniFFIType.Primitive(TypeKind.UInt8) } } });
        imported.Records.Add(new() { Name = "item", Fields = { new() { Name = "code", Type = UniFFIType.Primitive(TypeKind.UInt64) } } });
        local.Records.Add(new()
        {
            Name = "pair",
            Fields = { new() { Name = "first", Type = here }, new() { Name = "second", Type = there } }
        });

        var result = Run("""
            using UniFFISharp.Streams;
            public static class Probe
            {
                public static unsafe (int, long, bool) Run()
                {
                    var pair = new Client.Pair(new Client.Item(3), new Data.Item(ulong.MaxValue));
                    var converter = Client.FfiConverterTypePair.INSTANCE;
                    byte* bytes = stackalloc byte[9];
                    var stream = new BigEndianStream(bytes, 9);
                    converter.Write(pair, ref stream);
                    long written = stream.Position;
                    stream.Position = 0;
                    return (converter.AllocationSize(pair), written, converter.Read(ref stream) == pair);
                }
            }
            """);
        Assert.Equal((9, 9L, true), result);
        Assert.False(TypeHelper.TryGetFixedAllocationSize(there, local, out _));
        Assert.True(TypeHelper.TryGetFixedAllocationSize(there, imported, out var size));
        Assert.Equal(8, size);
    }

    [Fact]
    public void ImportedDataEnumCannotInheritTheLocalFlatEnumWidth()
    {
        local.Enums.Add(new() { Name = "state", Variants = { new() { Name = "waiting" } } });
        var type = new UniFFIType { Kind = TypeKind.Enum, Name = "state", ModulePath = "data_model::events" };
        Assert.False(TypeHelper.TryGetFixedAllocationSize(type, local, out _));

        type.ModulePath = "CLIENT::events";
        Assert.True(TypeHelper.TryGetFixedAllocationSize(type, local, out var size));
        Assert.Equal(4, size);
    }
}
