using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiCoexistenceTests
{
    private static BoltFfiMetadataEnvelope Envelope(string functions) => BoltFfiMetadataEnvelope.Parse($$$$"""
        {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
         "package":{"name":{"parts":["pixeval_native"]}},
         "bindings":{"Native":{"decls":[{{{{functions}}}}]}}}
        """)!;

    private static string Function(string name, string crate, string returns = "\"Bool\"", string execution = "\"Synchronous\"", string parameters = "[]") => $$$$"""
        {"Function":{"name":{"parts":["{{{{name}}}}"]},
         "symbol":{"name":"boltffi_function_{{{{crate}}}}_{{{{name}}}}"},
         "callable":{"receiver":null,"params":{{{{parameters}}}},
         "returns":{"plan":{"DirectViaReturnSlot":{"ty":{{{{returns}}}}}}},
         "error":"None","execution":{{{{execution}}}}}}}
        """;

    [Fact]
    public void AggregateExportsKeepTheirComponentCratesAndAreDeduplicated()
    {
        var envelope = Envelope(Function("version", "pixeval_native", "\"String\"") + "," +
            Function("is_pixiv_host", "pixeval_maho") + "," +
            Function("locate_server_name", "pixeval_maho", "{\"Custom\":\"UnsupportedOpaque\"}"));
        var routed = BoltFfiCoexistence.Prepare(new[] { envelope, envelope }, new[] { "pixeval_native", "pixeval_maho" });

        Assert.Equal(2, routed.Count);
        var maho = Assert.Single(routed, e => e.Package.PackageName == "pixeval_maho");
        Assert.Equal("PixevalMaho", maho.Package.Name.ToPascalCase());
        Assert.Equal("IsPixivHost", Assert.Single(maho.Bindings.Native!.Decls).DeclName);
        Assert.Equal(3, envelope.Bindings.Native!.Decls.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RouteInstanceStreamsWithTheReceiverEvenWhenAnotherCrateOwnsTheFreeName(
        bool streamFirst, bool mapped)
    {
        const string receiver = """{"Class":{"id":0,"name":"pixeval_maho_feed","release_symbol":"release_feed"}}""";
        const string streams = """
            {"Stream":{"name":"values","owner":0,"item":{"Direct":{"ty":"I32","size":4}},
                       "protocol":{"subscribe":"boltffi_stream_pixeval_native_feed_values_subscribe"}}},
            {"Stream":{"name":"lines","owner":0,"item":{"Encoded":{"ty":"String","shape":"Buffer"}}}}
            """;
        var envelope = Envelope(streamFirst ? streams + "," + receiver : receiver + "," + streams);
        var names = new Dictionary<string, string> { ["Values"] = "other" };
        if (mapped) names["PixevalMahoFeed"] = "feed_api";
        var routed = BoltFfiCoexistence.Prepare([envelope, envelope],
            ["other", "feed_api", "pixeval_maho", "pixeval_native"], names);
        var group = Assert.Single(routed);
        Assert.Equal(mapped ? "feed_api" : "pixeval_maho", group.Package.PackageName);
        Assert.Equal(envelope.Bindings.Native!.Decls, group.Bindings.Native!.Decls);
        string source = BoltFfiCodeGenerator.Generate(group, "pixeval_native.dll", "Bindings");
        var assembly = GeneratedBindings.Compile(source);
        var feed = assembly.GetType("Bindings.PixevalMahoFeed", true)!;
        Assert.Equal(typeof(IAsyncEnumerable<int>), feed.GetMethod("Values")!.ReturnType);
        Assert.Equal(typeof(IAsyncEnumerable<string>), feed.GetMethod("Lines")!.ReturnType);
    }

    [Theory]
    [InlineData("{\"Optional\":\"String\"}")]
    [InlineData("{\"Sequence\":\"Bytes\"}")]
    [InlineData("{\"Map\":{\"key\":\"String\",\"value\":\"Bytes\"}}")]
    [InlineData("{\"Record\":\"Point\"}")]
    public void SupportedReturnShapesCanBind(string returns)
    {
        var function = Envelope(Function("test", "pixeval_native", returns)).Bindings.Native!.Decls[0].Function!;
        Assert.True(BoltFfiCoexistence.CanBind(function));
    }

    [Theory]
    [InlineData("{\"Custom\":\"UnknownOpaque\"}")]
    public void UnsupportedReturnShapesRetainUniFfi(string returns)
    {
        var function = Envelope(Function("test", "pixeval_native", returns)).Bindings.Native!.Decls[0].Function!;
        Assert.False(BoltFfiCoexistence.CanBind(function));
    }

    [Fact]
    public void NativeAsyncProtocolIsSupportedAndCanBind()
    {
        var function = Envelope(Function("ping", "pixeval_native", "\"String\"", "{\"Asynchronous\":{}}")).Bindings.Native!.Decls[0].Function!;
        Assert.True(function.IsAsync);
        Assert.True(BoltFfiCoexistence.CanBind(function));
    }

    [Fact]
    public void MissingExportCannotBeSelectedByAnOverride()
    {
        var uniffi = new FnMetadata { Name = "ping" };
        Assert.Equal(InteropEngine.UniFFI, InteropArbitrator.SelectBestEngine(uniffi, null, InteropEngine.BoltFFI));
        var bolt = new BoltFfiFunctionDecl { Name = new BoltFfiCanonicalName { Parts = { "test" } } };
        Assert.Equal(InteropEngine.BoltFFI, InteropArbitrator.SelectBestEngine(null, bolt, InteropEngine.UniFFI));
    }

    [Fact]
    public void RustBooleansUseOneByteMarshalling()
    {
        var envelope = Envelope(Function("invert", "pixeval_native", parameters:
            "[{\"name\":{\"parts\":[\"value\"]},\"payload\":{\"Value\":{\"Direct\":{\"ty\":\"Bool\"}}}}]"));
        string source = BoltFfiCodeGenerator.Generate(envelope, "pixeval_native.dll", "Pixeval.Ffi");
        Assert.Contains("public static partial class PixevalNativeMethods", source);
        Assert.Contains("internal static extern byte boltffi_function_pixeval_native_invert(byte value);", source);
        Assert.DoesNotContain("[MarshalAs(UnmanagedType.U1)]", source);
        Assert.DoesNotContain("[return: MarshalAs(UnmanagedType.U1)]", source);
        Assert.Contains("!= 0;", source);
        Assert.Contains("value ? (byte)1 : (byte)0", source);

        string directRecordJson = """
            {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
             "package":{"name":{"parts":["pixeval_native"]}},
             "bindings":{"Native":{"decls":[{"Record":{"Direct":{"name":{"parts":["flags"]},"fields":[
                {"key":{"Named":{"parts":["enabled"]}},"ty":"Bool","default":null,"doc":null}
             ],"doc":null}}}]}}}
            """;
        var recEnv = BoltFfiMetadataEnvelope.Parse(directRecordJson)!;
        string recSource = BoltFfiCodeGenerator.Generate(recEnv, "pixeval_native.dll", "Pixeval.Ffi");
        Assert.Contains("[field: MarshalAs(UnmanagedType.U1)] bool Enabled", recSource);
    }

    [Fact]
    public void ErrorEnumWithUniFfiDefinitionEmitsDecoderExtensionOnly()
    {
        string json = """
        {"magic":"boltffi.bindings","format":{"major":0,"minor":1},"surface":"Native",
         "package":{"name":{"parts":["test_pkg"]}},
         "bindings":{"Native":{"decls":[
            {"Enum":{"Data":{"name":{"parts":["config","error"]},"role":"ErrorPayload",
             "variants":[{"name":{"parts":["io"]},"tag":0,"payload":{"Struct":[{"key":{"Named":{"parts":["message"]}},"ty":"String"}]}},
                         {"name":{"parts":["yaml"]},"tag":1,"payload":{"Struct":[{"key":{"Named":{"parts":["message"]}},"ty":"String"}]}}]}}}
         ]}}}
        """;
        var envelope = BoltFfiMetadataEnvelope.Parse(json)!;
        var uniffiErrors = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ConfigError" };
        string source = BoltFfiCodeGenerator.Generate(envelope, "test.dll", "Test.Namespace", uniffiDefinedErrorEnums: uniffiErrors);

        Assert.Contains("public partial class ConfigError", source);
        Assert.Contains("internal static ConfigError Decode(ref WireReader reader)", source);
        Assert.Contains("0 => new ConfigError.Io(reader.ReadString())", source);
        Assert.Contains("1 => new ConfigError.Yaml(reader.ReadString())", source);
        // It should NOT declare the variant child classes or constructors (UniFFI owns those)
        Assert.DoesNotContain("public sealed partial class Io", source);
        Assert.DoesNotContain("protected ConfigError(", source);
    }
}
