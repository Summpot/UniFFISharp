using System;
using System.Text;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class MetadataLiteralTests
{
    [Theory]
    [InlineData(0, "\"a\\n\\\"\"")]
    [InlineData(1, "7UL")]
    [InlineData(2, "7f")]
    [InlineData(3, "true")]
    [InlineData(4, "null")]
    [InlineData(6, "null")]
    [InlineData(7, "null")]
    [InlineData(8, null)]
    [InlineData(99, null)]
    public void ReadingAndSkippingDefaultsConsumeTheSameNestedLiteral(byte tag, string? expected)
    {
        byte[] value = tag switch
        {
            0 => [3, (byte)'a', 10, 34],
            1 or 2 => [1, (byte)'7'],
            3 => [1],
            _ => []
        };
        var type = new UniFFIType
        {
            Kind = TypeKind.Option,
            InnerType = UniFFIType.Primitive(tag == 2 ? TypeKind.Float32 : TypeKind.UInt64)
        };
        byte[] data = [1, 1, 5, tag, .. value, 42];
        var reader = new MetadataReader(data);
        var skip = new MetadataReader(data);
        Assert.Equal(expected, reader.ReadOptionalDefault("field", type));
        skip.SkipOptionalDefault();
        Assert.Equal(reader.Position, skip.Position);
        Assert.Equal(42, skip.ReadUInt8());
    }

    [Fact]
    public void SkippingStillRejectsTruncatedAndInvalidUtf8()
    {
        Assert.Throws<DecoderFallbackException>(() => new MetadataReader([0, 1, 255]).SkipLiteral());
        Assert.Throws<InvalidOperationException>(() => new MetadataReader([1, 1, 5]).SkipOptionalDefault());
        var reader = new MetadataReader([0, 1, 0, 42]);
        reader.SkipOptionalDefault();
        reader.SkipOptionalDefault();
        Assert.Equal(42, reader.ReadUInt8());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyNonFlatVariantsCarryDiscriminantsAndFields(bool flat)
    {
        byte[] payload = flat ? [] :
        [
            1, 5, 1, 1, (byte)'7', // Some(7)
            1, 1, (byte)'x', 0, 6, 0, 0, 0 // one i32 field
        ];
        var reader = new MetadataReader([1, 1, (byte)'V', 1, 1, (byte)'v', .. payload, 1, 0, (byte)'d', 42]);
        var variant = Assert.Single(flat ? reader.ReadFlatVariants() : reader.ReadVariants());
        Assert.Equal("V", variant.Name);
        Assert.Equal("d", variant.Docstring);
        if (flat) Assert.Empty(variant.Fields);
        else Assert.Equal(TypeKind.Int32, Assert.Single(variant.Fields).Type.Kind);
        Assert.Equal(42, reader.ReadUInt8());
    }
}
