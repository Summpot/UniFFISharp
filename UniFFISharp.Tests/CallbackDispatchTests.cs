using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class CallbackDispatchTests
{
    [Fact]
    public void EachMatchingCandidateAppearsOnceInDeclarationOrder()
    {
        CallbackImplementationInfo[] candidates =
        [
            new("global::Demo.Last", "Last", false, ["IObserver", "Demo.IObserver"]),
            new("global::Demo.Other", "Other", true, ["INewObserver", "Demo.XIObserver", "Demo.IOBSERVER", "Other.IObserver", "global::Other.IObserver"]),
            new("global::Demo.First", "First", true, ["global::Demo.IObserver"]),
            new("global::Demo.Last", "Last", false, ["Demo.IObserver"])
        ];

        var dispatch = new CallbackDispatch(candidates, "Demo");
        var targets = dispatch.Implementations("IObserver");
        Assert.Collection(targets,
            first =>
            {
                Assert.Equal("global::Demo.Last", first.TypeName);
                Assert.Equal("direct0", first.Local);
                Assert.Contains("typeof(global::Demo.Last)", first.Condition("obj"));
            },
            second =>
            {
                Assert.Equal("global::Demo.First", second.TypeName);
                Assert.Equal("direct1", second.Local);
                Assert.Equal("obj is global::Demo.First direct1", second.Condition("obj"));
            });
        Assert.Empty(dispatch.Implementations("IEmpty"));
        Assert.Empty(new CallbackDispatch(null, "Demo").Implementations("IObserver"));
    }

    private const string Targets = """
        using System;
        using UniFFISharp.Types;
        namespace Probe;
        public class Sink : IObserver { public int Run() => 1; }
        public sealed class Replacement : Sink, IObserver { int IObserver.Run() => 2; }
        public sealed class Inherited : Sink { public new int Run() => 3; }
        """;

    [Fact]
    public void UniFfiDirectBaseCallCannotBypassAnInterfaceReimplementation()
    {
        var method = new TraitMethodMetadata { Name = "run", ReturnType = UniFFIType.Primitive(TypeKind.Int32) };
        var library = CallbackLibrary.Compile([method], Targets + """

            internal static partial class _UniFFILib_probe
            {
                private static unsafe int Invoke(IObserver target)
                {
                    var vtable = (UniFfiVTableObserver*)table;
                    var id = FfiConverterTypeObserver.INSTANCE.Lower(target);
                    var status = new UniffiRustCallStatus();
                    int value = 0;
                    vtable->m0(id, (IntPtr)(&value), &status);
                    vtable->uniffiFree(id);
                    return status.IsSuccess() ? value : -1;
                }

                public static int[] Check()
                {
                    try { return [Invoke(new Sink()), Invoke(new Replacement()), Invoke(new Inherited())]; }
                    finally { Cleanup(); }
                }
            }
            """, specialize: true, sealedImplementation: false);
        Assert.Equal(new[] { 1, 2, 1 }, (int[])library.GetMethod("Check")!.Invoke(null, null)!);
    }

    [Fact]
    public void BoltFfiDirectBaseCallCannotBypassAnInterfaceReimplementation()
    {
        var callback = BoltFfiCallbackDecl.FromJson(JsonNode.Parse("""
            {"name":"observer","methods":[{"name":"run","callable":{"returns":{"ty":"I32"}}}]}
            """));
        callback.RegisterSymbol = callback.CreateHandleSymbol = "";
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Callback, Callback = callback } } };
        var library = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        string source = BoltFfiCodeGenerator.Generate(library, "probe.dll", "Probe",
            callbackImplementations: [new("global::Probe.Sink", "Sink", false, ["IObserver"])]);
        Assert.Contains("cb is global::Probe.Sink direct0", source);
        var assembly = GeneratedBindings.Compile(source, Targets + """

            internal static unsafe partial class ObserverBridge
            {
                private static int Invoke(IObserver target)
                {
                    using var proxy = (ObserverProxy)Wrap(Create(target));
                    return proxy.Run();
                }

                public static int[] Check() => [Invoke(new Sink()), Invoke(new Replacement()), Invoke(new Inherited())];
            }
            """);
        var bridge = assembly.GetType("Probe.ObserverBridge")!;
        Assert.Equal(new[] { 1, 2, 1 }, (int[])bridge.GetMethod("Check")!.Invoke(null, null)!);
    }
}
