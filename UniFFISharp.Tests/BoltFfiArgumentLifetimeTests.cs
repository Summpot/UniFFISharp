using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiArgumentLifetimeTests
{
    private static string Source()
    {
        var library = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Function":{"name":"send","symbol":"send","callable":{"params":[
                {"name":"title","ty":"String"},{"name":"data","ty":"Bytes"},
                {"name":"first","ty":"Uri"},{"name":"second","ty":"Uri"}]}}},
              {"Function":{"name":"post","symbol":"post","callable":{"execution":"Async","params":[
                {"name":"title","ty":"String"},{"name":"first","ty":"Uri"},{"name":"second","ty":"Uri"}]}}},
              {"Callback":{"name":"sink","methods":[{"name":"visit","callable":{"params":[
                {"name":"first","ty":"Uri"},{"name":"second","ty":"Uri"}]}}]}}
            ]}}}
            """);
        var callback = library!.Bindings.Native!.Decls.Last().Callback!;
        callback.RegisterSymbol = callback.CreateHandleSymbol = "";
        return BoltFfiCodeGenerator.Generate(library, "missing.dll", "Demo");
    }

    [Fact]
    public void EveryPoolRentalIsInsideItsFinallyScope()
    {
        var root = CSharpSyntaxTree.ParseText(Source()).GetRoot();
        var rents = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(e => e.Expression.ToString().EndsWith(".Rent", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, rents.Length);
        foreach (var rent in rents)
        {
            var rented = rent.Ancestors().OfType<AssignmentExpressionSyntax>().First().Left;
            var scope = Assert.Single(rent.Ancestors().OfType<TryStatementSyntax>());
            Assert.Contains($".Return({rented})", scope.Finally!.ToString());
        }
    }

    [Theory]
    [InlineData("Send")]
    [InlineData("Post")]
    [InlineData("Visit")]
    public void EncodingALaterArgumentCanThrowWithoutLeakingWriters(string method)
    {
        // Count disposals while running the real stack-first encoder. The first URI
        // needs an array rental, and the null second URI fails before the native call.
        var assembly = GeneratedBindings.Compile(Source(), """
            using System;
            namespace Demo;
            internal ref struct ValueWireWriter
            {
                private UniFFISharp.BoltFfi.ValueWireWriter inner;
                public static int Live;
                public ValueWireWriter(Span<byte> initial)
                {
                    inner = new(initial);
                    Live++;
                }
                public int Length => inner.Length;
                public ReadOnlySpan<byte> RawBufferSpan => inner.RawBufferSpan;
                public void WriteUri(Uri value) => inner.WriteUri(value);
                public void Dispose() { inner.Dispose(); Live--; }
            }
            public sealed class Probe : ISink
            {
                public void Visit(Uri first, Uri second) => throw new Exception("Unexpected dispatch");
                public static int Run(string method)
                {
                    var longUri = new Uri("https://example.org/" + new string('x', 500));
                    try
                    {
                        switch (method)
                        {
                            case "Send": JobsMethods.Send(new string('a', 2048), new byte[3000], longUri, null); break;
                            case "Post": _ = JobsMethods.PostAsync(new string('a', 2048), longUri, null); break;
                            default:
                            {
                                using var proxy = (SinkProxy)SinkBridge.Wrap(SinkBridge.Create(new Probe()));
                                proxy.Visit(longUri, null);
                                break;
                            }
                        }
                    }
                    catch (NullReferenceException) { return ValueWireWriter.Live; }
                    throw new Exception("Expected a failed encoder");
                }
            }
            """);
        var run = assembly.GetType("Demo.Probe", true)!.GetMethod("Run")!;
        Assert.Equal(0, run.Invoke(null, [method]));
    }
}
