using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class MetadataCallableTests
{
    [Theory]
    [InlineData(0, 36216)] // Function
    [InlineData(1, 8447)]  // Method
    [InlineData(7, 7752)]  // Constructor
    [InlineData(10, 32870)] // Trait method
    public void ReadItemHonorsEachHeaderAndChecksumsThroughTheLastDocByte(byte code, ushort checksum)
    {
        byte[] owner = code == 0 ? [] : [1, (byte)'T'];
        byte[] index = code == 10 ? [0x78, 0x56, 0x34, 0x12] : [];
        byte[] data =
        [
            99, // previous symbol
            code, 1, (byte)'m', .. owner, .. index,
            1, (byte)'f', 1, 1, (byte)'o', 1, // name, original name, async
            1, 1, (byte)'p', 11, 1, 1, 1, 0, 1, (byte)'q', // one ref string with a default
            23, 6, 14, 1, (byte)'m', 1, (byte)'E', // Result<i32, E>
            1, 0, (byte)'d',
            42 // next symbol
        ];
        var reader = new MetadataReader(data, 1, data.Length - 1);
        var item = reader.ReadItem();
        Assert.Equal(data.Length - 2, reader.Position);
        Assert.Equal(42, reader.ReadUInt8());

        switch (code)
        {
            case 0:
                var fn = Assert.IsType<FnMetadata>(item);
                Check(fn.ModulePath, fn.Name, fn.IsAsync, fn.Inputs, fn.ReturnType, fn.Throws, fn.Docstring, fn.Checksum);
                break;
            case 1:
                var method = Assert.IsType<MethodMetadata>(item);
                Assert.Equal("T", method.SelfName);
                Check(method.ModulePath, method.Name, method.IsAsync, method.Inputs, method.ReturnType, method.Throws, method.Docstring, method.Checksum);
                break;
            case 7:
                var ctor = Assert.IsType<ConstructorMetadata>(item);
                Assert.Equal("T", ctor.SelfName);
                Check(ctor.ModulePath, ctor.Name, ctor.IsAsync, ctor.Inputs, null, ctor.Throws, ctor.Docstring, ctor.Checksum);
                break;
            case 10:
                var trait = Assert.IsType<TraitMethodMetadata>(item);
                Assert.Equal("T", trait.TraitName);
                Assert.Equal(0x12345678u, trait.Index);
                Check(trait.ModulePath, trait.Name, trait.IsAsync, trait.Inputs, trait.ReturnType, trait.Throws, trait.Docstring, trait.Checksum);
                break;
        }

        void Check(string module, string name, bool async, List<FnParamMetadata> inputs,
            UniFFIType? result, UniFFIType? error, string? doc, ushort? actual)
        {
            Assert.Equal("m", module);
            Assert.Equal("f", name);
            Assert.True(async);
            var param = Assert.Single(inputs);
            Assert.Equal("p", param.Name);
            Assert.Equal(PassBy.Ref, param.PassBy);
            Assert.Equal(TypeKind.String, param.Type.Kind);
            Assert.Equal("\"q\"", param.DefaultValue);
            if (code != 7) Assert.Equal(TypeKind.Int32, result?.Kind);
            Assert.Equal(TypeKind.Enum, error?.Kind);
            Assert.Equal("E", error?.Name);
            Assert.Equal("d", doc);
            Assert.Equal(checksum, actual);
        }

        for (int length = 1; length < data.Length - 2; length++)
        {
            var truncated = new MetadataReader(data, 1, length);
            Assert.Throws<InvalidOperationException>(() => truncated.ReadItem());
            Assert.InRange(truncated.Position, 0, length);
        }
    }
}
