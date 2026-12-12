using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiRecordSizeTests
{
    [Fact]
    public void DeepReferencesRetainPartialSumsAndStopAtVariableOrCyclicFields()
    {
        const int depth = 2048;
        var component = new ComponentInterface();
        var root = UniFFIType.Primitive(TypeKind.UInt64);
        var flag = UniFFIType.Primitive(TypeKind.Boolean);
        for (int i = 0; i < depth; i++)
            root = AddRecord(component, flag, root, flag);

        Assert.True(TypeHelper.TryGetFixedAllocationSize(root, component, out int width));
        Assert.Equal(8 + 2 * depth, width);

        var leaf = component.Records[0].Fields[1];
        leaf.Type = UniFFIType.Primitive(TypeKind.String);
        Assert.False(TypeHelper.TryGetFixedAllocationSize(root, component, out width));
        Assert.Equal(0, width);
        leaf.Type = root;
        Assert.False(TypeHelper.TryGetFixedAllocationSize(root, component, out width));
        Assert.Equal(0, width);
    }

    [Fact]
    public void EmptyRecordContributesZeroAndRepeatedChildrenCannotWrapTheSize()
    {
        var component = new ComponentInterface();
        var empty = AddRecord(component);
        var root = UniFFIType.Primitive(TypeKind.UInt8);
        for (int i = 0; i < 30; i++)
            root = AddRecord(component, root, empty, root);

        Assert.True(TypeHelper.TryGetFixedAllocationSize(root, component, out int width));
        Assert.Equal(1 << 30, width);
        var overflow = AddRecord(component, root, root);
        Assert.False(TypeHelper.TryGetFixedAllocationSize(overflow, component, out width));
        Assert.Equal(0, width);
    }

    private static UniFFIType AddRecord(ComponentInterface component, params UniFFIType[] fields)
    {
        var record = new RecordMetadata { Name = "Level" + component.Records.Count };
        foreach (var field in fields) record.Fields.Add(new() { Type = field });
        component.Records.Add(record);
        return new UniFFIType { Kind = TypeKind.Record, Name = record.Name };
    }
}
