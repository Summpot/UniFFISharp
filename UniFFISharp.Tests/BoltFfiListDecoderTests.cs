using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiListDecoderTests
{
    [Fact]
    public void RecordUnionAndExceptionListsCheckCountBeforeAllocating()
    {
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","bindings":{"Native":{"decls":[
              {"Record":{"Direct":{"name":"point","fields":[{"key":"x","ty":"I32"}]}}},
              {"Record":{"Encoded":{"name":"row","fields":[{"key":"y","ty":"I32"}]}}},
              {"Enum":{"Data":{"name":"node","variants":[{"name":"leaf","tag":3},{"name":"other"}]}}},
              {"Enum":{"Data":{"name":"problem","is_error":true,"variants":[{"name":"missing","tag":3}]}}},
              {"Enum":{"Data":{"name":"shared","is_error":true,"variants":[{"name":"rejected","tag":3}]}}}
            ]}}}
            """)!;
        string source = BoltFfiCodeGenerator.Generate(envelope, "demo.dll", "Demo",
            uniffiDefinedErrorEnums: new() { "Shared" });
        var assembly = GeneratedBindings.Compile(source, """
            using System;
            using System.Collections.Generic;
            using System.IO;
            using UniFFISharp.BoltFfi;

            namespace Demo;
            public partial class Shared : Exception
            {
                public sealed class Rejected : Shared { }
            }

            public static class Probe
            {
                public static void Run()
                {
                    if (Check<Point>(Point.DecodeList).X != 3 || Check<Row>(Row.DecodeList).Y != 3 ||
                        Check<Node>(Node.DecodeList) is not Node.Leaf ||
                        Check<Problem>(Problem.DecodeList) is not Problem.Missing ||
                        Check<Shared>(Shared.DecodeList) is not Shared.Rejected)
                        throw new InvalidOperationException();
                }

                private static T Check<T>(WireReaderFunc<List<T>> decode)
                {
                    var valid = new WireReader(new byte[] { 0,0,0,0, 1,0,0,0, 3,0,0,0, 42 });
                    if (decode(ref valid).Count != 0) throw new InvalidOperationException();
                    var values = decode(ref valid);
                    if (values.Count != 1 || valid.ReadU8() != 42) throw new InvalidOperationException();

                    var overflow = new WireReader(new byte[] { 255,255,255,255 });
                    try { decode(ref overflow); throw new InvalidOperationException(); }
                    catch (OverflowException) { }

                    var truncated = new WireReader(new byte[] { 4,0,0,0, 1,2,3 });
                    try { decode(ref truncated); throw new InvalidOperationException(); }
                    catch (EndOfStreamException) { }
                    if (truncated.Position != 4) throw new InvalidOperationException();
                    return values[0];
                }
            }
            """);
        assembly.GetType("Demo.Probe", true)!.GetMethod("Run")!.Invoke(null, null);
    }

    [Theory]
    [InlineData("Point")]
    [InlineData("Node")]
    [InlineData("Problem")]
    public void TruncatedListsRejectImpossibleCountsBeforeDecodingTheFirstItem(string type)
    {
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","bindings":{"Native":{"decls":[
              {"Record":{"Direct":{"name":"point","fields":[{"key":"x","ty":"I32"}]}}},
              {"Enum":{"Data":{"name":"node","variants":[{"name":"leaf","tag":3}]}}},
              {"Enum":{"Data":{"name":"problem","is_error":true,"variants":[{"name":"missing","tag":3}]}}}
            ]}}}
            """)!;
        string source = BoltFfiCodeGenerator.Generate(envelope, "demo.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source, $$"""
            using System;
            using System.IO;
            using UniFFISharp.BoltFfi;
            namespace Demo;

            public static class Probe
            {
                public static int Read()
                {
                    var reader = new WireReader(new byte[] { 2,0,0,0, 3,0,0,0 });
                    try { {{type}}.DecodeList(ref reader); }
                    catch (EndOfStreamException) { return reader.Position; }
                    throw new InvalidOperationException("Truncated list accepted");
                }
            }
            """);
        Assert.Equal(4, assembly.GetType("Demo.Probe", true)!.GetMethod("Read")!.Invoke(null, null));
    }

    [Fact]
    public void ACountedDirectListConsumesExactlyItsPayload()
    {
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","bindings":{"Native":{"decls":[
              {"Record":{"Direct":{"name":"point","fields":[{"key":"x","ty":"I16"},{"key":"y","ty":"I32"}]}}}
            ]}}}
            """)!;
        string source = BoltFfiCodeGenerator.Generate(envelope, "demo.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source, """
            using UniFFISharp.BoltFfi;
            namespace Demo;

            public static class Probe
            {
                public static int[] Read()
                {
                    var reader = new WireReader(new byte[] {
                        6, 2,0,0,0, 1,0,0,0, 2,0,0,0, 3,0,0,0, 4,0,0,0, 5
                    });
                    int prefix = reader.ReadU8();
                    var list = Point.DecodeList(ref reader);
                    return [prefix, list.Count, list[0].X, list[0].Y, list[1].X, list[1].Y, reader.ReadU8()];
                }
            }
            """);
        var read = assembly.GetType("Demo.Probe", true)!.GetMethod("Read")!;
        Assert.Equal(new[] { 6, 2, 1, 2, 3, 4, 5 }, (int[])read.Invoke(null, null)!);
    }
}
