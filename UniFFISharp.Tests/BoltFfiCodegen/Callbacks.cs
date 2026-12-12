using System.Collections.Generic;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiCodeGenerator_GeneratesCallbackInterface()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["events", "core"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["events", "core"]}},
                  "decls": [
                    {
                      "Callback": {
                        "name": {"parts": ["event", "listener"]},
                        "methods": [
                          {
                            "name": {"parts": ["on", "event"]},
                            "symbol": "cb_on_event",
                            "callable": {
                              "execution": "Sync",
                              "returns": {},
                              "params": [
                                {
                                  "name": {"parts": ["event_id"]},
                                  "plan": {"Direct": {"Primitive": "I32"}}
                                },
                                {
                                  "name": {"parts": ["message"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          }
                        ]
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);

        string source = BoltFfiCodeGenerator.Generate(env!, "events_core.dll", "Events.Core");

        // Verify callback interface and bridge
        Assert.Contains("public partial interface IEventListener", source);
        Assert.Contains("void OnEvent(int eventId, string message);", source);
        Assert.Contains("EventListenerBridge", source);
        Assert.Contains("internal struct VTable", source);
        Assert.Contains("internal static BoltFFICallbackHandle Create(IEventListener? callback)", source);
        Assert.Contains("EventListenerProxy : IEventListener", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void CallbackImplementationInfo_Equality_AccountsForImplementedInterfacesAndIsSealed()
    {
        var info1 = new UniFFISharp.Generator.Arbitration.CallbackImplementationInfo(
            "MyNs.MyClass", "MyClass", isSealed: false, new List<string> { "IFoo" });
        var info2 = new UniFFISharp.Generator.Arbitration.CallbackImplementationInfo(
            "MyNs.MyClass", "MyClass", isSealed: false, new List<string> { "IFoo" });
        var infoWithNewInterface = new UniFFISharp.Generator.Arbitration.CallbackImplementationInfo(
            "MyNs.MyClass", "MyClass", isSealed: false, new List<string> { "IFoo", "IBar" });
        var infoSealed = new UniFFISharp.Generator.Arbitration.CallbackImplementationInfo(
            "MyNs.MyClass", "MyClass", isSealed: true, new List<string> { "IFoo" });

        Assert.Equal(info1, info2);
        Assert.Equal(info1.GetHashCode(), info2.GetHashCode());

        Assert.NotEqual(info1, infoWithNewInterface);
        Assert.NotEqual(info1, infoSealed);
    }
}
