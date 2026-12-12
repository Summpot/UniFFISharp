using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void BoltFfiCodeGenerator_GeneratesClassInitializersAndInstanceMethods()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["db", "client"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["db", "client"]}},
                  "decls": [
                    {
                      "Class": {
                        "name": {"parts": ["database", "session"]},
                        "release_symbol": "boltffi_release_database_session",
                        "initializers": [
                          {
                            "name": {"parts": ["new"]},
                            "symbol": "boltffi_database_session_new",
                            "callable": {
                              "execution": "Sync",
                              "returns": {"plan": {"DirectViaReturnSlot": {"Class": "DatabaseSession"}}},
                              "params": [
                                {
                                  "name": {"parts": ["conn_str"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          }
                        ],
                        "methods": [
                          {
                            "name": {"parts": ["query"]},
                            "symbol": "boltffi_database_session_query",
                            "callable": {
                              "execution": "Sync",
                              "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "String"}}},
                              "params": [
                                {
                                  "name": {"parts": ["sql"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          },
                          {
                            "name": {"parts": ["execute", "async"]},
                            "symbol": "boltffi_database_session_execute_async",
                            "callable": {
                              "execution": "Async",
                              "returns": {"plan": {"DirectViaReturnSlot": {"Primitive": "I32"}}},
                              "params": [
                                {
                                  "name": {"parts": ["sql"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          },
                          {
                            "name": {"parts": ["close"]},
                            "symbol": "boltffi_database_session_close",
                            "callable": {"execution": "Sync", "returns": {}, "params": []}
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

        string source = BoltFfiCodeGenerator.Generate(env!, "db_client.dll", "Db.Client");

        // Verify class generation
        Assert.Contains("public partial interface IDatabaseSession : IDisposable", source);
        Assert.Contains("public partial class DatabaseSession : IDatabaseSession, IDisposable", source);
        Assert.Contains("public DatabaseSession(string connStr)", source);
        Assert.Contains(": this(__Create_boltffi_database_session_new(connStr), true)", source);
        Assert.Contains("public string Query(string sql)", source);
        Assert.Contains("NativeMethods.boltffi_database_session_query(GetHandle(),", source);
        Assert.Contains("public Task<int> ExecuteAsync(string sql, CancellationToken cancellationToken = default)", source);
        Assert.Contains("public void Close()", source);
        Assert.Contains("NativeMethods.boltffi_database_session_close(GetHandle());", source);
        Assert.Contains("NativeMethods.boltffi_release_database_session(", source);

        // Verify NativeMethods
        Assert.Contains("internal static extern nint boltffi_database_session_new(nint connStr_ptr, nuint connStr_len);", source);
        Assert.Contains("internal static extern FfiBuf boltffi_database_session_query(nint handle, nint sql_ptr, nuint sql_len);", source);
        Assert.Contains("internal static extern nint boltffi_database_session_execute_async(nint handle, nint sql_ptr, nuint sql_len);", source);
        Assert.Contains("internal static extern void boltffi_database_session_close(nint handle);", source);
        Assert.Contains("internal static extern void boltffi_release_database_session(nint handle);", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void BoltFfiCodeGenerator_Parity_ClassAsyncStreamHeuristic()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "streams"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "streams"]}},
                  "decls": [
                    {
                      "Class": {
                        "name": {"parts": ["log", "stream"]},
                        "methods": [
                          {
                            "name": {"parts": ["next"]},
                            "symbol": "boltffi_log_stream_next",
                            "callable": {
                              "execution": "Async",
                              "returns": {"ty": {"Option": {"Primitive": "String"}}},
                              "params": []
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

        string source = BoltFfiCodeGenerator.Generate(env!, "parity_streams.dll", "Parity.Streams");

        // 1. Interface implements IAsyncEnumerable<string>
        Assert.Contains("public partial interface ILogStream : IDisposable, IAsyncEnumerable<string>", source);

        // 2. Class implements IAsyncEnumerable<string>
        Assert.Contains("public partial class LogStream : ILogStream, IDisposable, IAsyncEnumerable<string>", source);

        // 3. GetAsyncEnumerator method
        Assert.Contains("public async IAsyncEnumerator<string> GetAsyncEnumerator(CancellationToken cancellationToken = default)", source);
        Assert.Contains("var item = await NextAsync(cancellationToken).ConfigureAwait(false);", source);
        Assert.Contains("if (item is null)", source);
        Assert.Contains("yield break;", source);
        Assert.Contains("yield return item;", source);

        GeneratedBindings.AssertCompiles(source);
    }

    [Fact]
    public void BoltFfiCodeGenerator_Parity_InitializersAndCleanSignatures()
    {
        const string json = """
            {
              "magic": "boltffi.bindings",
              "format": {"major": 0, "minor": 1},
              "surface": "Native",
              "package": {"name": {"parts": ["parity", "classes"]}},
              "bindings": {
                "Native": {
                  "package": {"name": {"parts": ["parity", "classes"]}},
                  "decls": [
                    {
                      "Class": {
                        "name": {"parts": ["connection", "pool"]},
                        "release_symbol": "boltffi_release_connection_pool",
                        "initializers": [
                          {
                            "name": {"parts": ["new"]},
                            "symbol": "boltffi_connection_pool_new",
                            "callable": {
                              "execution": "Sync",
                              "returns": {},
                              "params": [
                                {
                                  "name": {"parts": ["conn_str"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          },
                          {
                            "name": {"parts": ["from", "config"]},
                            "symbol": "boltffi_connection_pool_from_config",
                            "callable": {
                              "execution": "Sync",
                              "returns": {},
                              "params": [
                                {
                                  "name": {"parts": ["path"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          },
                          {
                            "name": {"parts": ["connect", "async"]},
                            "symbol": "boltffi_connection_pool_connect_async",
                            "callable": {
                              "execution": "Async",
                              "returns": {},
                              "params": [
                                {
                                  "name": {"parts": ["uri"]},
                                  "plan": {"Direct": {"Primitive": "String"}}
                                }
                              ]
                            }
                          }
                        ],
                        "methods": [
                          {
                            "name": {"parts": ["execute"]},
                            "symbol": "boltffi_connection_pool_execute",
                            "callable": {
                              "execution": "Sync",
                              "returns": {"ty": {"Primitive": "I32"}},
                              "params": [
                                {
                                  "name": {"parts": ["query"]},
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

        string source = BoltFfiCodeGenerator.Generate(env!, "parity_classes.dll", "Parity.Classes");

        // 1. Initializer 'new' emits constructor with private helper
        Assert.Contains("public ConnectionPool(string connStr)", source);
        Assert.Contains(": this(__Create_boltffi_connection_pool_new(connStr), true)", source);
        Assert.Contains("private static nint __Create_boltffi_connection_pool_new(string connStr)", source);

        // 2. Named sync initializer emits static factory
        Assert.Contains("public static ConnectionPool FromConfig(string path)", source);

        // 3. Named async initializer emits async static factory
        Assert.Contains("public static Task<ConnectionPool> ConnectAsync(string uri, CancellationToken cancellationToken = default)", source);

        // 4. Instance method has clean safe public signature (no unsafe keyword)
        Assert.Contains("public int Execute(string query)", source);
        Assert.DoesNotContain("public unsafe int Execute", source);

        // 5. Internal pointer pinning is enclosed in unsafe { fixed(...) }
        Assert.Contains("unsafe", source);
        Assert.Contains("fixed (byte* query_ptr = query_span)", source);

        GeneratedBindings.AssertCompiles(source);
    }
}
