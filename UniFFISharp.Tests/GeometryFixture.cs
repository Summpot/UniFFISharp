using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

internal static class GeometryFixture
{
    internal static BoltFfiMetadataEnvelope Bolt()
    {
        string json = @"
        {
            ""magic"": ""boltffi.bindings"",
            ""format"": { ""major"": 0, ""minor"": 1 },
            ""surface"": ""Native"",
            ""package"": {
                ""name"": { ""parts"": [""geometry"", ""core""] }
            },
            ""bindings"": {
                ""Native"": {
                    ""package"": {
                        ""name"": { ""parts"": [""geometry"", ""core""] }
                    },
                    ""decls"": [
                        {
                            ""Record"": {
                                ""Direct"": {
                                    ""name"": { ""parts"": [""point""] },
                                    ""fields"": [
                                        { ""key"": { ""Name"": ""x"" }, ""ty"": { ""Primitive"": ""F64"" } },
                                        { ""key"": { ""Name"": ""y"" }, ""ty"": { ""Primitive"": ""F64"" } }
                                    ]
                                }
                            }
                        },
                        {
                            ""Enum"": {
                                ""name"": { ""parts"": [""shape"", ""kind""] },
                                ""variants"": [
                                    { ""name"": ""Circle"", ""discriminant"": 0 },
                                    { ""name"": ""Square"", ""discriminant"": 1 }
                                ]
                            }
                        },
                        {
                            ""Class"": {
                                ""name"": { ""parts"": [""canvas"", ""renderer""] },
                                ""release_symbol"": ""boltffi_class_release_canvas_renderer""
                            }
                        },
                        {
                            ""Function"": {
                                ""name"": { ""parts"": [""create"", ""point""] },
                                ""symbol"": ""boltffi_function_create_point"",
                                ""callable"": {
                                    ""execution"": ""Sync"",
                                    ""returns"": {
                                        ""plan"": {
                                            ""DirectViaReturnSlot"": {
                                                ""Record"": ""Point""
                                            }
                                        }
                                    },
                                    ""params"": [
                                        {
                                            ""name"": { ""parts"": [""x""] },
                                            ""plan"": { ""Direct"": { ""Primitive"": ""F64"" } }
                                        },
                                        {
                                            ""name"": { ""parts"": [""y""] },
                                            ""plan"": { ""Direct"": { ""Primitive"": ""F64"" } }
                                        }
                                    ]
                                }
                            }
                        },
                        {
                            ""Function"": {
                                ""name"": { ""parts"": [""render"", ""async""] },
                                ""symbol"": ""boltffi_function_render_async"",
                                ""callable"": {
                                    ""execution"": ""Async"",
                                    ""returns"": {
                                        ""plan"": {
                                            ""DirectViaReturnSlot"": {
                                                ""Primitive"": ""String""
                                            }
                                        }
                                    },
                                    ""params"": [
                                        {
                                            ""name"": { ""parts"": [""renderer""] },
                                            ""plan"": { ""Direct"": { ""Class"": ""CanvasRenderer"" } }
                                        },
                                        {
                                            ""name"": { ""parts"": [""title""] },
                                            ""plan"": { ""Direct"": { ""Primitive"": ""String"" } }
                                        }
                                    ]
                                }
                            }
                        }
                    ]
                }
            }
        }";

        var env = BoltFfiMetadataEnvelope.Parse(json);
        Assert.NotNull(env);
        return env!;
    }
}
