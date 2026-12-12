using System;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiEnumWireTests
{
    [Fact]
    public void ExplicitTagsRestartNumberingForBothEncodersAndEveryDecoder()
    {
        var native = new BoltFfiNativeBindings();
        foreach (string name in new[] { "flat", "data", "failure", "shared" })
        {
            var en = new BoltFfiEnumDecl
            {
                Name = new() { Parts = { name } }, IsCStyle = name == "flat", IsError = name == "failure"
            };
            en.Variants.Add(new() { Name = "first" });
            en.Variants.Add(new() { Name = "second", Discriminant = 8 });
            en.Variants.Add(new() { Name = "third" });
            en.Variants.Add(new() { Name = "fourth", Discriminant = 2 });
            en.Variants.Add(new() { Name = "last" });
            native.Decls.Add(new() { Kind = BoltFfiDeclKind.Enum, Enum = en });
        }
        var envelope = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        var source = BoltFfiCodeGenerator.Generate(envelope, "tags.dll", "Demo", uniffiDefinedErrorEnums: new() { "Shared" });
        var assembly = GeneratedBindings.Compile(source, """
            using System;
            using UniFFISharp.BoltFfi;
            namespace Demo;
            public partial class Shared : Exception
            {
                public sealed class First : Shared { }
                public sealed class Second : Shared { }
                public sealed class Third : Shared { }
                public sealed class Fourth : Shared { }
                public sealed class Last : Shared { }
            }
            public static class Probe
            {
                public static void Run()
                {
                    Span<byte> space = stackalloc byte[4];
                    foreach (int tag in new[] { 0, 8, 9, 2, 3 })
                    {
                        byte[] bytes = [(byte)tag, 0, 0, 0];
                        var first = new WireReader(bytes);
                        var second = new WireReader(bytes);
                        var third = new WireReader(bytes);
                        var data = Data.Decode(ref first);
                        var failure = Failure.Decode(ref second);
                        var shared = Shared.Decode(ref third);
                        string name = ((Flat)tag).ToString();
                        if (data.GetType().Name != name || failure.GetType().Name != name || shared.GetType().Name != name)
                            throw new InvalidOperationException("Decoder tag mismatch");
                        var heap = new WireWriter();
                        var stack = new ValueWireWriter(space);
                        data.Encode(heap);
                        failure.Encode(ref stack);
                        if (!heap.ToArray().AsSpan().SequenceEqual(bytes) || !stack.WrittenSpan.SequenceEqual(bytes))
                            throw new InvalidOperationException("Encoder tag mismatch");
                        stack.Dispose();
                    }
                }
            }
            """);
        assembly.GetType("Demo.Probe", true)!.GetMethod("Run")!.Invoke(null, null);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public void OptionalExceptionsAreReferenceTypesEvenForFlatTagsOrNativeUnions(
        bool cStyle, bool inferFromFunction, bool nativeUnions)
    {
        var error = new BoltFfiType { Kind = BoltFfiTypeKind.Enum, CustomTypeName = "Failure", IsCStyleEnum = cStyle };
        var definitions = new BoltFfiNativeBindings();
        definitions.Decls.Add(new()
        {
            Kind = BoltFfiDeclKind.Enum, Enum = new()
            {
                Name = new() { Parts = { "failure" } }, IsCStyle = cStyle, IsError = !inferFromFunction,
                Variants = { new() { Name = "Missing", Discriminant = 7 } }
            }
        });
        definitions.Decls.Add(new()
        {
            Kind = BoltFfiDeclKind.Record, Record = new()
            {
                Name = new() { Parts = { "reply" } },
                Fields = { new() { Name = "reason", Type = new() { Kind = BoltFfiTypeKind.Option, InnerType = error } } }
            }
        });
        if (inferFromFunction)
        {
            definitions.Decls.Add(new()
            {
                Kind = BoltFfiDeclKind.Function,
                Function = new()
                {
                    Name = new() { Parts = { "check" } }, Symbol = "check", HasError = true, ErrorType = error
                }
            });
        }
        definitions.Decls.Add(new()
        {
            Kind = BoltFfiDeclKind.Function,
            Function = new() { Name = new() { Parts = { "report" } }, Symbol = "report", Parameters = { new() { Name = "reason", Type = error } } }
        });
        var envelope = new BoltFfiMetadataEnvelope { Bindings = new() { Native = definitions } };
        var source = BoltFfiCodeGenerator.Generate(envelope, "reply.dll", "Demo",
            options: new CodeGeneratorOptions { UseNativeUnions = nativeUnions });
        var assembly = GeneratedBindings.Compile(source, """
            using Demo;
            using UniFFISharp.BoltFfi;
            public static class Probe
            {
                public static byte[][] RoundTrip(byte[] data)
                {
                    var reader = new WireReader(data);
                    var value = Reply.Decode(ref reader);
                    if ((value.Reason is Failure.Missing) != (data[0] == 1)) throw new System.InvalidOperationException();
                    var heap = new WireWriter();
                    var stack = new ValueWireWriter(stackalloc byte[16]);
                    value.Encode(heap);
                    value.Encode(ref stack);
                    return new[] { heap.ToArray(), stack.ToArray() };
                }
            }
            """);
        // Check the native import independently of the encoded record round trip.
        var import = assembly.GetType("Demo.NativeMethods", true)!.GetMethod("report",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
        if (cStyle && !inferFromFunction)
            Assert.Equal("Demo.Failure", Assert.Single(import.GetParameters()).ParameterType.FullName);
        else
            Assert.Equal(new[] { typeof(nint), typeof(nuint) }, Array.ConvertAll(import.GetParameters(), p => p.ParameterType));

        var method = assembly.GetType("Probe", true)!.GetMethod("RoundTrip")!;
        foreach (byte[] bytes in new byte[][] { [0], [1, 7, 0, 0, 0] })
        {
            var results = (byte[][])method.Invoke(null, [bytes])!;
            Assert.Equal(bytes, results[0]);
            Assert.Equal(bytes, results[1]);
        }
    }
}
