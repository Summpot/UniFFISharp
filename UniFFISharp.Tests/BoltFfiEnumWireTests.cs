using System;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiEnumWireTests
{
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
