using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UniFFISharp.BoltFfi;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiResultTests
{
    [Fact]
    public void SyncAndAsyncExportsAgreeOnSuccessTypesAndErrorOutputs()
    {
        (BoltFfiType Type, Type Managed, Type Native)[] types =
        [
            (BoltFfiType.Void, typeof(void), typeof(void)),
            (BoltFfiType.ParsePrimitive("Bool"), typeof(bool), typeof(byte)),
            (BoltFfiType.ParsePrimitive("F64"), typeof(double), typeof(double)),
            (BoltFfiType.ParsePrimitive("String"), typeof(string), typeof(FfiBuf)),
            (BoltFfiType.ParsePrimitive("Bytes"), typeof(byte[]), typeof(FfiBuf)),
            (new() { Kind = BoltFfiTypeKind.Option, InnerType = BoltFfiType.ParsePrimitive("I32") }, typeof(int?), typeof(FfiBuf)),
            (new() { Kind = BoltFfiTypeKind.Sequence, InnerType = BoltFfiType.ParsePrimitive("String") }, typeof(List<string>), typeof(FfiBuf))
        ];
        var native = new BoltFfiNativeBindings();
        var envelope = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        envelope.Package.Name.Parts.Add("results");
        var cases = new List<(string Symbol, bool Async, bool Throws, Type Managed, Type Native)>();
        foreach (var type in types)
        foreach (bool async in new[] { false, true })
        foreach (bool throws in new[] { false, true })
        {
            string symbol = "get" + cases.Count;
            var fn = new BoltFfiFunctionDecl
            {
                Symbol = symbol, Name = new() { Parts = { symbol } },
                IsAsync = async, HasError = throws, ReturnType = type.Type,
                AsyncPollSymbol = symbol + "_poll", AsyncCompleteSymbol = symbol + "_complete",
                AsyncCancelSymbol = symbol + "_cancel", AsyncFreeSymbol = symbol + "_free"
            };
            native.Decls.Add(new() { Kind = BoltFfiDeclKind.Function, Function = fn });
            var managed = !async ? type.Managed : type.Managed == typeof(void)
                ? typeof(Task) : typeof(Task<>).MakeGenericType(type.Managed);
            cases.Add((symbol, async, throws, managed, type.Native));
        }

        var source = BoltFfiCodeGenerator.Generate(envelope, "results.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source);
        var managedMethods = assembly.GetType("Demo.ResultsMethods", true)!;
        var imports = assembly.GetType("Demo.NativeMethods", true)!;
        foreach (var (symbol, async, throws, managed, value) in cases)
        {
            string name = "G" + symbol[1..] + (async ? "Async" : "");
            Assert.Equal(managed, managedMethods.GetMethod(name)!.ReturnType);
            var import = imports.GetMethod(symbol + (async ? "_complete" : ""), BindingFlags.Static | BindingFlags.NonPublic)!;
            Assert.Equal(throws ? typeof(FfiBuf) : value, import.ReturnType);
            var outputs = import.GetParameters().Skip(async ? 2 : 0).ToArray();
            if (throws && value != typeof(void))
                Assert.Equal(value.MakeByRefType(), Assert.Single(outputs).ParameterType);
            else
                Assert.Empty(outputs);
        }
    }

    [Theory]
    [InlineData("Synchronous")]
    [InlineData("Async")]
    public void RecordErrorsDecodeAsValuesAndCompileAsManagedExceptions(string execution)
    {
        var library = BoltFfiMetadataEnvelope.Parse($$"""
            {"magic":"boltffi.bindings","bindings":{"Native":{"decls":[
              {"Record":{"Encoded":{"id":0,"name":"fault","fields":[
                {"key":"code","ty":"I32"},{"key":"reason","ty":"String"}
              ]} } },
              {"Function":{"name":"check","symbol":"check","callable":{"execution":"{{execution}}",
                "returns":{"plan":{"DirectViaOutPointer":{"ty":"I32"} } },
                "error":{"EncodedViaReturnSlot":{"ty":{"Record":0} } } } } }
            ]} } }
            """);
        string source = BoltFfiCodeGenerator.Generate(library!, "results.dll", "Demo");
        Assert.Contains("global::Demo.Fault.Decode(ref", source);
        GeneratedBindings.Compile(source);
    }
}
