using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiAsyncStreamTests
{
    [Fact]
    public void FirstAsyncParameterlessOptionalNextWinsIncludingOriginalNames()
    {
        var optional = new UniFFIType { Kind = TypeKind.Option, InnerType = UniFFIType.Primitive(TypeKind.Int64) };
        var source = new ObjectMetadata
        {
            Methods =
            {
                new() { Name = "next", IsAsync = false, ReturnType = optional },
                new() { Name = "next", IsAsync = true, Inputs = { new() }, ReturnType = optional },
                new() { Name = "next", IsAsync = true, ReturnType = optional.InnerType },
                new() { Name = "next", IsAsync = true, ReturnType = new() { Kind = TypeKind.Option } },
                new() { Name = "read", IsAsync = true, ReturnType = optional }
            }
        };
        var component = new ComponentInterface();
        Assert.Null(AsyncStreamHeuristic.Detect(source, component));

        var renamed = new MethodMetadata { Name = "poll", OrigName = "NEXT", IsAsync = true, ReturnType = optional };
        source.Methods.Add(renamed);
        source.Methods.Add(new() { Name = "next", IsAsync = true, ReturnType = optional });
        var descriptor = Assert.IsType<AsyncStreamDescriptor>(AsyncStreamHeuristic.Detect(source, component));
        Assert.Same(renamed, descriptor.NextMethod);
        Assert.Same(optional.InnerType, descriptor.ItemType);
        Assert.Equal("long", descriptor.CSharpItemType);
        Assert.True(descriptor.IsValueType);
    }
}
