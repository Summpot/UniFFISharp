using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiCollectionTests
{
    [Fact]
    public void NestedMapsSetsAndOptionsKeepTheSameLambdaTypesThroughBothWriters()
    {
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","bindings":{"Native":{"decls":[
              {"Record":{"name":"batch","fields":[
                {"key":"words","ty":{"Map":{"key":"String","value":{"Sequence":{"Option":{"Set":"I32"}}}}}},
                {"key":"notes","ty":{"Sequence":{"Map":{"key":"U32","value":{"Option":{"Sequence":"String"}}}}}}
              ]}}
            ]}}}
            """);
        string source = BoltFfiCodeGenerator.Generate(envelope!, "batch.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source, """
            using System;
            using System.Collections.Generic;
            using UniFFISharp.BoltFfi;
            namespace Demo;

            public static class Probe
            {
                public static void Run()
                {
                    var batch = new Batch(new() { ["x"] = [null, new() { 7, 8 }] },
                        [new() { [1] = null, [2] = ["λ", ""] }]);
                    var heap = new WireWriter();
                    var stack = new ValueWireWriter(stackalloc byte[8]);
                    try
                    {
                        batch.Encode(heap);
                        batch.Encode(ref stack);
                        if (!heap.ToArray().AsSpan().SequenceEqual(stack.WrittenSpan))
                            throw new Exception("Nested encoders disagree");
                        var reader = new WireReader(stack.WrittenSpan);
                        var decoded = Batch.Decode(ref reader);
                        if (reader.Position != stack.Length || decoded.Words["x"][0] != null ||
                            !decoded.Words["x"][1].SetEquals(new[] { 7, 8 }) ||
                            decoded.Notes[0][1] != null || decoded.Notes[0][2][0] != "λ")
                            throw new Exception("Incorrect nested decode");
                    }
                    finally { stack.Dispose(); }
                }
            }
            """);
        assembly.GetType("Demo.Probe", true)!.GetMethod("Run")!.Invoke(null, null);
    }

    [Fact]
    public void DirectRecordVectorsUseTheSameQualifiedElementForPinningByteLengthAndRead()
    {
        var element = new BoltFfiType { Kind = BoltFfiTypeKind.Record, CustomTypeName = "point" };
        var vector = new BoltFfiType { Kind = BoltFfiTypeKind.Sequence, InnerType = element, IsDirectVec = true };
        var function = new BoltFfiFunctionDecl
        {
            Symbol = "echo_points", Name = new() { Parts = { "echo_points" } },
            Parameters = { new() { Name = "points", Type = vector } }, ReturnType = vector
        };
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Function, Function = function } } };
        var envelope = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        string source = BoltFfiCodeGenerator.Generate(envelope, "demo.dll", "Demo", additionalUsings: ["Shared"],
            typeToNamespace: new Dictionary<string, string> { ["Point"] = "global::Shared" });
        Assert.Contains("fixed (global::Shared.Point* points_ptr", source);
        Assert.Contains("checked((nuint)points_span.Length * (nuint)global::System.Runtime.CompilerServices.Unsafe.SizeOf<global::Shared.Point>())", source);
        Assert.Contains("ReadDirectList<global::Shared.Point>()", source);

        // Execute the generated native length expression separately. A count
        // above 4 GiB / sizeof(Point) must not wrap before conversion to usize.
        var call = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Single(node => node.Expression.ToString() == "NativeMethods.echo_points");
        var length = call.ArgumentList.Arguments[1].Expression;
        var assembly = GeneratedBindings.Compile(source, """
            namespace Shared;
            public readonly record struct Point(int X, int Y);
            """, $$"""
            public static class Probe
            {
                public static nuint Size(int count)
                {
                    var points_span = new { Length = count };
                    return {{length}};
                }
            }
            """);
        var size = assembly.GetType("Probe", true)!.GetMethod("Size")!.CreateDelegate<Func<int, nuint>>();
        Assert.Equal((nuint)24, size(3));
        if (IntPtr.Size == 8) Assert.Equal(4_294_967_304UL, (ulong)size(536_870_913));
        else Assert.Throws<OverflowException>(() => size(536_870_913));
    }
}
