using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiCallbackDispatchTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GeneratedProxyCallsItsCdeclTableAndReleasesClonesIndependently(bool specialize)
    {
        var callback = BoltFfiCallbackDecl.FromJson(JsonNode.Parse("""
            {"name":"observer","methods":[
              {"name":"post","callable":{"params":[{"name":"event","ty":"String"},{"name":"payload","ty":"Bytes"}]}},
              {"name":"accept","callable":{"params":[{"name":"enabled","ty":"Bool"},{"name":"message","ty":"String"}],
                "returns":{"ty":"Bool"}}},
              {"name":"scale","callable":{"params":[{"name":"input","ty":"I64"}],"returns":{"ty":"I64"}}}
            ]}
            """));
        // Use the generated table in both directions without registering an external DLL.
        callback.RegisterSymbol = callback.CreateHandleSymbol = "";
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Callback, Callback = callback } } };
        var metadata = new BoltFfiMetadataEnvelope { Bindings = new() { Native = native } };
        var implementation = new CallbackImplementationInfo("global::Demo.Sink", "Sink", true, ["Demo.IObserver"]);
        string source = BoltFfiCodeGenerator.Generate(metadata, "demo.dll", "Demo",
            callbackImplementations: specialize ? [implementation] : null);
        Assert.Equal(specialize, source.Contains("if (cb is global::Demo.Sink direct0)"));
        var assembly = GeneratedBindings.Compile(source, """
            using System;
            using UniFFISharp.BoltFfi;
            namespace Demo;

            public sealed class Sink : IObserver
            {
                public int Total;
                public void Post(string @event, byte[] payload) => Total += @event.Length + payload.Length;
                public bool Accept(bool enabled, string message) => enabled && message == "λ";
                public long Scale(long input) => input < 0 ? throw new InvalidOperationException() : input * 2;
            }

            internal static unsafe partial class ObserverBridge
            {
                static partial void TryDevirtualizeScale(IObserver target, long input, ref long result, ref bool handled)
                {
                    if (input != 9) return;
                    result = 81;
                    handled = true;
                }

                public static void Run()
                {
                    var target = new Sink();
                    var first = Create(target);
                    var proxy = (ObserverProxy)Wrap(first);
                    proxy.Post(new string('λ', 600), new byte[1024]);
                    if (target.Total != 1624 || !proxy.Accept(true, "λ") || proxy.Accept(false, "λ"))
                        throw new Exception("Incorrect slice or byte boolean");
                    if (proxy.Scale(8) != 16 || proxy.Scale(9) != 81 || proxy.Scale(-1) != 0)
                        throw new Exception("Incorrect dispatch, hook or exception barrier");

                    var copy = Create(proxy);
                    if (copy.handle == first.handle) throw new Exception("Clone reused handle");
                    using var clone = (ObserverProxy)Wrap(copy);
                    proxy.Dispose();
                    proxy.Dispose();
                    if (clone.Scale(7) != 14 || Handles.TryGet(first.handle, out _))
                        throw new Exception("Incorrect clone lifetime");
                    try { proxy.Scale(1); throw new Exception("Disposed proxy remained callable"); }
                    catch (ObjectDisposedException) { }
                    var table = (VTable*)first.vtable;
                    if (table->scale(first.handle, 4) != 0 || table->clone(first.handle) != 0)
                        throw new Exception("Expired handle was accepted");
                    clone.Dispose();
                    if (Handles.TryGet(copy.handle, out _)) throw new Exception("Leaked clone");
                }
            }
            """);
        assembly.GetType("Demo.ObserverBridge", true)!.GetMethod("Run")!.Invoke(null, null);
    }
}
