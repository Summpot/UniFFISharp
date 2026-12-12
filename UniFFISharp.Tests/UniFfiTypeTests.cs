using System;
using UniFFISharp.Converters;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiTypeTests
{
    [Theory]
    [InlineData(TypeKind.UInt8, "byte", "u8", typeof(byte))]
    [InlineData(TypeKind.Int8, "sbyte", "i8", typeof(sbyte))]
    [InlineData(TypeKind.UInt16, "ushort", "u16", typeof(ushort))]
    [InlineData(TypeKind.Int16, "short", "i16", typeof(short))]
    [InlineData(TypeKind.UInt32, "uint", "u32", typeof(uint))]
    [InlineData(TypeKind.Int32, "int", "i32", typeof(int))]
    [InlineData(TypeKind.UInt64, "ulong", "u64", typeof(ulong))]
    [InlineData(TypeKind.Int64, "long", "i64", typeof(long))]
    [InlineData(TypeKind.Float32, "float", "f32", typeof(float))]
    [InlineData(TypeKind.Float64, "double", "f64", typeof(double))]
    public void NumericImportsAndWireSizesMatchRuntimeConverters(TypeKind kind, string keyword, string suffix, Type managed)
    {
        var type = UniFFIType.Primitive(kind);
        Assert.Equal(keyword, TypeHelper.ToCSharpType(type));
        Assert.Equal(keyword, TypeHelper.ToFfiType(type));
        Assert.Equal(keyword, TypeHelper.FutureCompleteFfiType(type));
        Assert.Equal(suffix, TypeHelper.FutureSuffix(type));
        Assert.True(TypeHelper.IsCSharpValueType(type));
        Assert.True(TypeHelper.IsFfiPrimitive(type));
        Assert.True(TypeHelper.IsStreamPrimitive(type));
        Assert.True(TypeHelper.TryGetFixedAllocationSize(type, out int width));

        string converter = TypeHelper.ConverterClassName(type);
        Assert.Equal("FfiConverter" + kind, converter);
        Assert.Equal(kind.ToString(), TypeHelper.ToTypeIdentifier(type));
        Type runtime = typeof(FfiConverterInt32).Assembly.GetType("UniFFISharp.Converters." + converter, true)!;
        Assert.Equal(new[] { managed, managed }, runtime.BaseType!.GetGenericArguments());
        Assert.Equal(width, runtime.GetMethod("AllocationSizeStatic")!.Invoke(null, [Activator.CreateInstance(managed)]));
    }

    [Fact]
    public void NonNumericTypesKeepTheirDistinctFfiAndWireRepresentations()
    {
        var boolean = UniFFIType.Primitive(TypeKind.Boolean);
        Assert.False(TypeHelper.IsFfiPrimitive(boolean));
        Assert.True(TypeHelper.IsStreamPrimitive(boolean));
        Assert.Equal("bool", TypeHelper.ToCSharpType(boolean));
        Assert.Equal("sbyte", TypeHelper.ToFfiType(boolean));
        Assert.True(TypeHelper.TryGetFixedAllocationSize(boolean, out int bytes));
        Assert.Equal(1, bytes);

        foreach (var kind in new[] { TypeKind.Duration, TypeKind.Timestamp })
        {
            var type = UniFFIType.Primitive(kind);
            Assert.False(TypeHelper.IsStreamPrimitive(type));
            Assert.True(TypeHelper.IsCSharpValueType(type));
            Assert.True(TypeHelper.TryGetFixedAllocationSize(type, out int size));
            Assert.Equal(12, size);
            Assert.Equal("RustBuffer", TypeHelper.ToFfiType(type));
        }
        var obj = UniFFIType.Primitive(TypeKind.Interface);
        var callback = UniFFIType.Primitive(TypeKind.CallbackInterface);
        Assert.Equal("u64", TypeHelper.FutureSuffix(obj));
        Assert.Equal("u64", TypeHelper.FutureSuffix(callback));
        Assert.Equal("IntPtr", TypeHelper.FutureCompleteFfiType(obj));
        Assert.Equal("ulong", TypeHelper.FutureCompleteFfiType(callback));
        Assert.Equal("void", TypeHelper.FutureSuffix(null));
        Assert.Equal("void", TypeHelper.FutureCompleteFfiType(null));
    }

    [Fact]
    public void EnumClassificationFollowsTheCurrentMetadataAcrossGenerations()
    {
        var variant = new VariantMetadata { Name = "Ready" };
        var definition = new EnumMetadata { Name = "State", Variants = { variant } };
        var component = new ComponentInterface { CrateName = "test", Enums = { definition } };
        var type = new UniFFIType { Kind = TypeKind.Enum, Name = "State" };
        Assert.True(component.IsFlatEnum(type.Name));
        Assert.False(component.IsFlatEnum("state"));
        Assert.True(TypeHelper.TryGetFixedAllocationSize(type, component, out int size));
        Assert.Equal(4, size);
        Assert.Contains("public enum State", CodeGenerator.Generate(component, "test.dll"));

        variant.Fields.Add(new FieldMetadata { Name = "id", Type = UniFFIType.Primitive(TypeKind.UInt64) });
        Assert.False(component.IsFlatEnum(type.Name));
        Assert.False(TypeHelper.TryGetFixedAllocationSize(type, component, out _));
        Assert.False(TypeHelper.IsCSharpValueType(type, component));
        Assert.True(TypeHelper.IsCSharpValueType(type, component, useNativeUnions: true));
        Assert.Contains("public abstract partial record State", CodeGenerator.Generate(component, "test.dll"));

        variant.Fields.Clear();
        definition.Shape = EnumShape.ErrorFlat;
        Assert.False(component.IsFlatEnum(type.Name));
        Assert.False(TypeHelper.TryGetFixedAllocationSize(type, component, out _));
        Assert.Contains("public partial class State : UniffiException", CodeGenerator.Generate(component, "test.dll"));
    }

    [Fact]
    public void CompositeConverterIdentifiersExcludeExternalNamespaces()
    {
        var other = new UniFFIType { Kind = TypeKind.Record, Name = "sample_id", ModulePath = "data-model::types" };
        var map = new UniFFIType
        {
            Kind = TypeKind.Map,
            KeyType = UniFFIType.Primitive(TypeKind.Bytes),
            ValueType = new() { Kind = TypeKind.Sequence, InnerType = new() { Kind = TypeKind.Option, InnerType = other } }
        };
        Assert.Equal("Dictionary<byte[], List<DataModel.SampleId?>>", TypeHelper.ToCSharpType(map, "root"));
        Assert.Equal("DataModel.FfiConverterTypeSampleId", TypeHelper.ConverterClassName(other, "root"));
        Assert.Equal("FfiConverterMapByteArray_SequenceOptionalSampleId", TypeHelper.ConverterClassName(map, "root"));
        Assert.Equal("rust_buffer", TypeHelper.FutureSuffix(map));
    }
}
