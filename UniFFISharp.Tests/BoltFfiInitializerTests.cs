using System.Linq;
using System.Threading.Tasks;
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
}
