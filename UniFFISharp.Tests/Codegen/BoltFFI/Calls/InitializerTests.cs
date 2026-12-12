using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using UniFFISharp.BoltFfi;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiInitializerTests
{
    private static BoltFfiMetadataEnvelope Library() => BoltFfiMetadataEnvelope.Parse("""
        {"magic":"boltffi.bindings","package":{"name":"sessions"},"bindings":{"Native":{"decls":[
          {"Class":{"name":"session","release_symbol":"release_session","initializers":[
            {"name":"new","symbol":"new_session","callable":{"params":[
              {"name":"path","plan":{"Direct":{"Primitive":"String"}}}
            ]}},
            {"name":"with_config","symbol":"create_session","callable":{"params":[]}},
            {"name":"load","symbol":"load_session","callable":{"execution":"Async","params":[]}}
          ]}}
        ]}}}
        """)!;

    [Fact]
    public void GeneratingFactoriesDoesNotRewriteCachedReturnTypesOrSymbols()
    {
        var library = Library();
        var initializers = library.Bindings.Native!.Decls.Single().Class!.Initializers;
        var returns = initializers.Select(init => init.ReturnType).ToArray();
        var load = initializers.Last();
        load.AsyncPollSymbol = load.AsyncCompleteSymbol = load.AsyncCancelSymbol = load.AsyncFreeSymbol = null!;

        string first = BoltFfiCodeGenerator.Generate(library, "sessions.dll", "Sessions");
        Assert.Equal(returns, initializers.Select(init => init.ReturnType));
        Assert.Null(load.AsyncPollSymbol);
        Assert.Null(load.AsyncCompleteSymbol);
        Assert.Null(load.AsyncCancelSymbol);
        Assert.Null(load.AsyncFreeSymbol);
        Assert.Contains("NativeMethods.load_session_complete(future, out FfiStatus status)", first);
        Assert.Equal(first, BoltFfiCodeGenerator.Generate(library, "sessions.dll", "Sessions"));
    }

    [Fact]
    public void EncodedConstructorAndFactoriesReturnTheRightManagedTypes()
    {
        var source = BoltFfiCodeGenerator.Generate(Library(), "sessions.dll", "Sessions");
        var type = GeneratedBindings.Compile(source).GetType("Sessions.Session", throwOnError: true)!;
        Assert.NotNull(type.GetConstructor([typeof(string)]));
        Assert.Equal(type, type.GetMethod("WithConfig")!.ReturnType);
        Assert.Equal(typeof(Task<>).MakeGenericType(type), type.GetMethod("LoadAsync")!.ReturnType);
    }

    [Theory]
    [InlineData("String")]
    [InlineData("I64")]
    public void FallibleConstructorsAndFactoriesWriteHandlesAndReturnErrors(string parameter)
    {
        var library = Library();
        var cls = library.Bindings.Native!.Decls.Single().Class!;
        cls.Initializers[0].Parameters[0].Type = BoltFfiType.ParsePrimitive(parameter);
        foreach (var init in cls.Initializers)
        {
            init.HasError = true;
            init.ErrorType = BoltFfiType.ParsePrimitive("String");
            init.ReturnType = BoltFfiType.Class("Session");
        }

        library.Bindings.Native.Decls.Add(new()
        {
            Kind = BoltFfiDeclKind.Function,
            Function = new()
            {
                Name = new() { Parts = { "lookup" } }, Symbol = "lookup_session",
                ReturnType = BoltFfiType.Class("Session"), HasError = true,
                ErrorType = BoltFfiType.ParsePrimitive("String")
            }
        });
        string source = BoltFfiCodeGenerator.Generate(library, "sessions.dll", "Sessions");
        var assembly = GeneratedBindings.Compile(source);
        var type = assembly.GetType("Sessions.Session", true)!;
        Assert.NotNull(type.GetConstructor([parameter == "String" ? typeof(string) : typeof(long)]));
        Assert.Equal(type, type.GetMethod("WithConfig")!.ReturnType);
        Assert.Equal(typeof(Task<>).MakeGenericType(type), type.GetMethod("LoadAsync")!.ReturnType);

        var imports = assembly.GetType("Sessions.NativeMethods", true)!;
        foreach (string symbol in new[] { "new_session", "create_session", "boltffi_async_load_session_complete", "lookup_session" })
        {
            var method = imports.GetMethod(symbol, BindingFlags.Static | BindingFlags.NonPublic)!;
            Assert.Equal(typeof(FfiBuf), method.ReturnType);
            var handle = method.GetParameters().Last();
            Assert.True(handle.IsOut);
            Assert.Equal(typeof(ulong).MakeByRefType(), handle.ParameterType);
        }
    }
}
