using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiParameterTests
{
    private static readonly string[] Names =
    [
        "handle", "retBuf", "reader", "outVal", "outNativeVal", "outReader", "errBuf", "errObj", "errReader",
        "errMsg", "ex", "asyncFutureHandle", "cancellationToken", "status", "retVal", "future", "class"
    ];

    private static BoltFfiFunctionDecl Method(string name, BoltFfiType type, bool async, bool throws = false) => new()
    {
        Name = new() { Parts = { name } }, Symbol = name,
        IsAsync = async, ReturnType = type, HasError = throws,
        AsyncPollSymbol = name + "_poll", AsyncCompleteSymbol = name + "_complete",
        AsyncCancelSymbol = name + "_cancel", AsyncFreeSymbol = name + "_free",
        Parameters = Names.Select(n => new BoltFfiParamDecl { Name = n, Type = BoltFfiType.ParsePrimitive("I32") }).ToList()
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UserParametersDoNotCollideWithClassHandlesErrorBuffersOrCompletion(bool async)
    {
        var integer = BoltFfiType.ParsePrimitive("I32");
        var sequence = new BoltFfiType { Kind = BoltFfiTypeKind.Sequence, InnerType = integer };
        var lookup = Method("lookup", sequence, async, throws: true);
        lookup.ErrorType = new BoltFfiType { Kind = BoltFfiTypeKind.Record, CustomTypeName = "Fault" };
        var session = new BoltFfiClassDecl
        {
            Name = new() { Parts = { "session" } }, ReleaseSymbol = "release",
            Initializers = { Method("open", BoltFfiType.Void, async) },
            Methods = { Method("read", sequence, async), lookup, Method("count", integer, async, throws: true) }
        };
        var native = new BoltFfiNativeBindings
        {
            Decls =
            {
                new() { Kind = BoltFfiDeclKind.Record, Record = new() { Name = new() { Parts = { "fault" } } } },
                new() { Kind = BoltFfiDeclKind.Class, Class = session },
                new() { Kind = BoltFfiDeclKind.Function, Function = Method("create", BoltFfiType.Class("Session"), async) }
            }
        };
        var envelope = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        envelope.Package.Name.Parts.Add("client");
        string source = BoltFfiCodeGenerator.Generate(envelope, "client.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source);
        string suffix = async ? "Async" : "";
        void Check(string type, string method)
        {
            var args = assembly.GetType("Demo." + type, true)!.GetMethod(method + suffix)!.GetParameters();
            Assert.Equal(Names.Length + (async ? 1 : 0), args.Length);
            Assert.Equal(Names, args.Take(Names.Length).Select(p => p.Name));
            Assert.All(args.Take(Names.Length), p => Assert.Equal(typeof(int), p.ParameterType));
            if (async)
            {
                Assert.Equal(typeof(CancellationToken), args[^1].ParameterType);
                Assert.True(args[^1].HasDefaultValue);
                Assert.DoesNotContain(args[^1].Name, Names);
                Assert.Contains($"<param name=\"{args[^1].Name}\">", source);
            }
        }
        Check("ClientMethods", "Create");
        Check("Session", "Open");
        foreach (string method in new[] { "Read", "Lookup", "Count" })
        {
            Check("ISession", method);
            Check("Session", method);
        }
        var args = assembly.GetType("Demo.NativeMethods", true)!
            .GetMethod("read", BindingFlags.NonPublic | BindingFlags.Static)!.GetParameters();
        Assert.Equal(typeof(IntPtr), args[0].ParameterType);
        Assert.Equal(Names, args.Skip(1).Select(p => p.Name));
        Assert.Equal(Names.Length + 1, args.Select(p => p.Name).Distinct().Count());
        Assert.Equal(Names, lookup.Parameters.Select(p => p.Name));
    }
}
