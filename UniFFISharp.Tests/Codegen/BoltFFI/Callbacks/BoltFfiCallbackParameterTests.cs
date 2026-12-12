using System.Linq;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiCallbackParameterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProxyAndCdeclArgumentsDoNotShadowFieldsHooksOrDirectTargets(bool specialize)
    {
        var callback = BoltFfiCallbackDecl.FromJson(JsonNode.Parse("""
            {"name":"observer","methods":[{"name":"read","callable":{
              "params":[{"name":"handle","ty":"I32"},{"name":"vtable","ty":"I32"},{"name":"cb","ty":"String"},
                        {"name":"target","ty":"Bool"},{"name":"result","ty":"I32"},{"name":"handled","ty":"I32"},
                        {"name":"direct0","ty":"I32"}],
              "returns":{"ty":"I32"}}}]}
            """));
        callback.RegisterSymbol = callback.CreateHandleSymbol = "";
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Callback, Callback = callback } } };
        var metadata = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        var implementation = new CallbackImplementationInfo("global::Demo.Sink", "Sink", true, ["Demo.IObserver"]);
        string source = BoltFfiCodeGenerator.Generate(metadata, "demo.dll", "Demo",
            callbackImplementations: specialize ? [implementation] : null);
        var assembly = GeneratedBindings.Compile(source, """
            namespace Demo;
            public sealed class Sink : IObserver
            {
                public int Read(int a, int b, string c, bool d, int e, int f, int g) =>
                    (a,b,c,d,e,f,g) == (1,2,"λ",false,5,6,7) ? 42 : -1;
            }

            internal static unsafe partial class ObserverBridge
            {
                static partial void TryDevirtualizeRead(IObserver __target, int handle, int vtable, string cb, bool target,
                    int result, int handled, int direct0, ref int __result, ref bool __handled)
                {
                    if (target && cb == "λ")
                    {
                        __handled = true;
                        __result = result * 10 + handled;
                    }
                }

                public static int[] Run()
                {
                    using var proxy = (ObserverProxy)Wrap(Create(new Sink()));
                    int Read(bool hook) => proxy.Read(cb: "λ", vtable: 2, handle: 1, result: 5, handled: 6, target: hook, direct0: 7);
                    return [Read(false), Read(true)];
                }
            }
            """);
        var bridge = assembly.GetType("Demo.ObserverBridge", true)!;
        Assert.Equal(new[] { 42, 56 }, (int[])bridge.GetMethod("Run")!.Invoke(null, null)!);
        foreach (var type in new[] { "Demo.IObserver", "Demo.ObserverProxy" })
            Assert.Equal(new[] { "handle", "vtable", "cb", "target", "result", "handled", "direct0" },
                assembly.GetType(type, true)!.GetMethod("Read")!.GetParameters().Select(p => p.Name));
    }
}
