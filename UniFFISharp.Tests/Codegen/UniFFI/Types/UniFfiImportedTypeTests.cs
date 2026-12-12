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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NullableEnumUsesTheImportedRepresentation(bool importedIsFlat)
    {
        var maybe = OptionalState(importedIsFlat);
        local.Records.Add(new() { Name = "wrapper", Fields = { new() { Name = "status", Type = maybe } } });

        string present = importedIsFlat ? "Data.State.Ready" : "new Data.State.Ready(3)";
        var result = Run($$"""
            using UniFFISharp.Streams;
            public static class Probe
            {
                public static unsafe (int, long, bool) Run()
                {
                    var first = new Client.Wrapper(null);
                    var second = new Client.Wrapper({{present}});
                    var converter = Client.FfiConverterTypeWrapper.INSTANCE;
                    byte* bytes = stackalloc byte[7];
                    var stream = new BigEndianStream(bytes, 7);
                    converter.Write(first, ref stream);
                    converter.Write(second, ref stream);
                    var size = converter.AllocationSize(first) + converter.AllocationSize(second);
                    long written = stream.Position;
                    stream.Position = 0;
                    return (size, written, bytes[0] == 0 && bytes[1] == 1 &&
                        converter.Read(ref stream) == first && converter.Read(ref stream) == second);
                }
            }
            """);
        int expected = importedIsFlat ? 6 : 7;
        Assert.Equal((expected, (long)expected, true), result);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AsyncEnumeratorAndRenamedNextMethodShareTheImportedItemType(bool importedIsFlat)
    {
        var stream = new ObjectMetadata
        {
            Name = "events",
            Methods =
            {
                new() { Name = "poll", OrigName = "NEXT", IsAsync = true, ReturnType = OptionalState(importedIsFlat) }
            }
        };
        local.Objects.Add(stream);
        var result = Run("""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            public static class Probe
            {
                public static Task<Data.State?> Poll(Client.IEvents stream) => stream.PollAsync();
                public static bool Run() => typeof(IAsyncEnumerable<Data.State>).IsAssignableFrom(typeof(Client.IEvents));
            }
            """);
        Assert.True(Assert.IsType<bool>(result));
    }

    private UniFFIType OptionalState(bool importedIsFlat)
    {
        static EnumMetadata State(bool flat)
        {
            var variant = new VariantMetadata { Name = "ready" };
            if (!flat) variant.Fields.Add(new() { Name = "code", Type = UniFFIType.Primitive(TypeKind.UInt8) });
            return new EnumMetadata { Name = "state", Variants = { variant } };
        }

        local.Enums.Add(State(!importedIsFlat));
        imported.Enums.Add(State(importedIsFlat));
        var state = new UniFFIType { Kind = TypeKind.Enum, Name = "state", ModulePath = "data_model::api" };
        return new UniFFIType { Kind = TypeKind.Option, InnerType = state };
    }
}
