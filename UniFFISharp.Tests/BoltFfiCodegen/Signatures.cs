using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiCodeGenerator_Parity_DocCommentsAndDefaultValues()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "docs"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "docs"]}},
                  "decls": [
                    {
                      "Constant": {
                        "name": {"parts": ["default", "port"]},
                        "ty": {"Primitive": "I32"},
                        "value": "5432",
                        "doc": "Default database port."
                      }
                    },
                    {
                      "Record": {
                        "Encoded": {
                          "name": {"parts": ["db", "config"]},
                          "doc": "Database configuration parameters.",
                          "fields": [
                            {
                              "key": {"Name": "timeout"},
                              "ty": {"Primitive": "I32"},
                              "doc": "Timeout in seconds.",
                              "default": "30"
                            },
                            {
                              "key": {"Name": "host"},
                              "ty": {"Primitive": "String"},
                              "doc": "Host address."
                            },
                            {
                              "key": {"Name": "retries"},
                              "ty": {"Primitive": "I32"},
                              "doc": "Retry count.",
                              "default": "3"
                            }
                          ]
                        }
                      }
                    },
                    {
                      "Stream": {
                        "name": {"parts": ["metric", "events"]},
                        "doc": "Stream of real-time metrics.",
                        "item": {"ty": {"Primitive": "I64"}}
                      }
                    },
                    {
                      "Function": {
                        "name": {"parts": ["connect"]},
                        "symbol": "boltffi_parity_connect",
                        "doc": "Connects to the database server.",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"Void": {}},
                          "params": [
                            {
                              "name": {"parts": ["host"]},
                              "doc": "Host address.",
                              "plan": {"Direct": {"Primitive": "String"}}
                            },
                            {
                              "name": {"parts": ["port"]},
                              "doc": "Port number.",
                              "default": "5432",
                              "plan": {"Direct": {"Primitive": "I32"}}
                            }
                          ]
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);

        string source = BoltFfiCodeGenerator.Generate(env!, "parity_docs.dll", "Parity.Docs");

        // 1. Constant doc comments
        Assert.Contains("/// <summary>", source);
        Assert.Contains("/// Default database port.", source);
        Assert.Contains("public const int DefaultPort = 5432;", source);

        // 2. Record doc comments and field ordering (required 'host' first, optional 'timeout' and 'retries' after)
        Assert.Contains("/// Database configuration parameters.", source);
        Assert.Contains("/// <param name=\"Host\">", source);
        Assert.Contains("/// Host address.", source);
        Assert.Contains("/// <param name=\"Timeout\">", source);
        Assert.Contains("/// Timeout in seconds.", source);
        Assert.Contains("public partial record struct DbConfig(string Host, int Timeout = 30, int Retries = 3)", source);
        Assert.Contains("return new DbConfig(Timeout: reader.ReadI32(), Host: reader.ReadString(), Retries: reader.ReadI32());", source);

        // 3. Stream doc comments
        Assert.Contains("/// Stream of real-time metrics.", source);
        Assert.Contains("public static IAsyncEnumerable<long> MetricEvents(CancellationToken cancellationToken = default)", source);

        // 4. Function doc comments and default value
        Assert.Contains("/// Connects to the database server.", source);
        Assert.Contains("/// <param name=\"port\">", source);
        Assert.Contains("/// Port number.", source);
        Assert.Contains("public static void Connect(string host, int port = 5432)", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void BoltFfiCodeGenerator_Parity_ReservedKeywordsEscaping()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "keywords"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "keywords"]}},
                  "decls": [
                    {
                      "Callback": {
                        "name": {"parts": ["event"]},
                        "doc": "Event handler callback.",
                        "methods": [
                          {
                            "name": {"parts": ["on", "event"]},
                            "symbol": "cb_on_event",
                            "callable": {
                              "execution": "Sync",
                              "returns": {},
                              "params": [
                                {
                                  "name": {"parts": ["string"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          }
                        ]
                      }
                    },
                    {
                      "Function": {
                        "name": {"parts": ["dispatch"]},
                        "symbol": "boltffi_parity_dispatch",
                        "callable": {
                          "execution": "Sync",
                          "returns": {"Void": {}},
                          "params": [
                            {"name": {"parts": ["event"]}, "plan": {"Direct": {"Primitive": "String"}}},
                            {"name": {"parts": ["params"]}, "plan": {"Direct": {"Primitive": "Bytes"}}},
                            {"name": {"parts": ["class"]}, "plan": {"Direct": {"Primitive": "I32"}}}
                          ]
                        }
                      }
                    }
                  ]
                }
              }
            }
            """;

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);

        string source = BoltFfiCodeGenerator.Generate(env!, "parity_keywords.dll", "Parity.Keywords");

        // 1. Callback interface name stripped of '@' (IEvent, not I@Event)
        Assert.Contains("public partial interface IEvent", source);
        Assert.Contains("void OnEvent(string @string);", source);
        Assert.Contains("public sealed unsafe class EventProxy : IEvent", source);

        // 2. Dispatch function parameters escaped with '@'
        Assert.Contains("public static void Dispatch(string @event, byte[] @params, int @class)", source);

        // 3. Local variables do not contain '@'
        Assert.Contains("event_span", source);
        Assert.Contains("params_span", source);
        Assert.DoesNotContain("@event_span", source);
        Assert.DoesNotContain("@params_span", source);

        GeneratedBindings.AssertCompiles(source);
    }
}
