using System.Collections.Immutable;
using System.IO;
using Microsoft.CodeAnalysis;
using Xunit;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Tests;

public class NamespaceConfigTests
{
    private static string ReadEditorConfig(string key, string value)
    {
        var config = AnalyzerConfig.Parse($"is_global = true\r\n{key} = {value}\r\n",
            Path.Combine(Path.GetTempPath(), "config.editorconfig"));
        return AnalyzerConfigSet.Create(ImmutableArray.Create(config)).GlobalConfigOptions.AnalyzerOptions[key];
    }

    [Theory]
    [InlineData(";", "MyCompany.Sdk")]
    [InlineData(",", "MyCompany.Sdk,sub_alpha=Security,sub_legacy=global::LegacyVendor")]
    [InlineData("|", "MyCompany.Sdk|sub_alpha=Security|sub_legacy=global::LegacyVendor")]
    public void RawEditorConfigValuesRespectRoslynCommentSyntax(string separator, string expected)
    {
        string value = $"MyCompany.Sdk{separator}sub_alpha=Security{separator}sub_legacy=global::LegacyVendor";
        Assert.Equal(expected, ReadEditorConfig("build_property.UniFFINamespace", value));
    }

    [Fact]
    public void EncodedMappingsSurviveEditorConfigParsing()
    {
        const string value = "MyCompany.Sdk;sub_alpha=Security;sub_legacy=global::LegacyVendor";
        string base64 = "base64:" + System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(value));
        foreach (string encoded in new[]
        {
            ReadEditorConfig("build_property._UniFFINamespaceEncoded", System.Uri.EscapeDataString(value)),
            ReadEditorConfig("build_property.UniFFINamespace", base64)
        })
        {
            var config = new NamespaceConfig(encoded);
            Assert.Equal("MyCompany.Sdk", config.RootNamespace);
            Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
            Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
        }
    }

    [Fact]
    public void TestEmptyConfig()
    {
        var config = new NamespaceConfig("");
        Assert.Equal(string.Empty, config.RootNamespace);
        Assert.Equal("MyCrate", config.ResolveNamespace("my_crate", true));
        Assert.Equal("SubCrate", config.ResolveNamespace("sub_crate", false));
    }

    [Fact]
    public void GlobalRootAndAbsoluteOverridesKeepOneNamespaceSpelling()
    {
        var config = new NamespaceConfig("global::Root.App, child=Ext, alias=GLOBAL::Other, flat=");
        Assert.Equal("Root.App", config.ResolveNamespace("core", true));
        Assert.Equal("Root.App.Ext", config.ResolveNamespace("child", false));
        Assert.Equal("Root.App", config.ResolveNamespace("flat", false));
        Assert.Equal("Other", config.ResolveNamespace("alias", false));
        Assert.Equal("Root.App.Unknown", config.ResolveNamespace("unknown", false));
    }

    [Fact]
    public void StandaloneUniFfiDeclaresAnUnqualifiedNamespace()
    {
        var component = new ComponentInterface { CrateName = "test", Namespace = "global::Root.App" };
        var source = CodeGenerator.Generate(component, "test.dll");
        Assert.Contains("namespace Root.App;", source);
        GeneratedBindings.Compile(source);
    }

    [Fact]
    public void TestSingleRootNamespace()
    {
        var config = new NamespaceConfig("MyCompany.Sdk");
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);
        Assert.Equal("MyCompany.Sdk", config.ResolveNamespace("umbrella", true));
        Assert.Equal("MyCompany.Sdk.SubAlpha", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("MyCompany.Sdk.SubBeta", config.ResolveNamespace("sub-beta", false));
    }

    [Fact]
    public void TestMultiCrateRelativeAndGlobal()
    {
        var config = new NamespaceConfig("MyCompany.Sdk;sub_alpha=Security;sub_legacy=global::LegacyVendor;sub_dot=.Deep.Feature;sub_same=");
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);

        // Root crate
        Assert.Equal("MyCompany.Sdk", config.ResolveNamespace("umbrella", true));

        // Relative sub-crate
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));

        // Global sub-crate
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));

        // Sub-crate with leading dot
        Assert.Equal("MyCompany.Sdk.Deep.Feature", config.ResolveNamespace("sub_dot", false));

        // Sub-crate placed in root namespace
        Assert.Equal("MyCompany.Sdk", config.ResolveNamespace("sub_same", false));

        // Unmapped sub-crate
        Assert.Equal("MyCompany.Sdk.SubOther", config.ResolveNamespace("sub_other", false));
    }

    [Fact]
    public void TestHyphenatedCrateInMapping()
    {
        var config = new NamespaceConfig("MyCompany.Sdk;sub-alpha=Security");
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub-alpha", false));
    }

    [Fact]
    public void TestNoRootNamespaceOnlyMappings()
    {
        var config = new NamespaceConfig("sub_alpha=Security;sub_legacy=global::LegacyVendor");
        Assert.Equal(string.Empty, config.RootNamespace);
        Assert.Equal("Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
        Assert.Equal("Umbrella", config.ResolveNamespace("umbrella", true));
        Assert.Equal("SubOther", config.ResolveNamespace("sub_other", false));
    }

    [Fact]
    public void TestMultiCrateWithCommas()
    {
        var config = new NamespaceConfig("MyCompany.Sdk, sub_alpha=Security, sub_legacy=global::LegacyVendor, sub_dot=.Deep.Feature, sub_same=");
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);
        Assert.Equal("MyCompany.Sdk", config.ResolveNamespace("umbrella", true));
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
        Assert.Equal("MyCompany.Sdk.Deep.Feature", config.ResolveNamespace("sub_dot", false));
        Assert.Equal("MyCompany.Sdk", config.ResolveNamespace("sub_same", false));
        Assert.Equal("MyCompany.Sdk.SubOther", config.ResolveNamespace("sub_other", false));
    }

    [Fact]
    public void TestMultiCrateWithPipes()
    {
        var config = new NamespaceConfig("MyCompany.Sdk|sub_alpha=Security|sub_legacy=global::LegacyVendor|sub_dot=.Deep.Feature|sub_same=");
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);
        Assert.Equal("MyCompany.Sdk", config.ResolveNamespace("umbrella", true));
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
    }

    [Fact]
    public void TestBase64Config()
    {
        string raw = "MyCompany.Sdk;sub_alpha=Security;sub_legacy=global::LegacyVendor";
        string b64 = "base64:" + System.Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(raw));
        var config = new NamespaceConfig(b64);
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
    }

    [Fact]
    public void TestHexConfig()
    {
        string raw = "MyCompany.Sdk;sub_alpha=Security;sub_legacy=global::LegacyVendor";
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(raw);
        string hex = "hex:" + System.BitConverter.ToString(bytes).Replace("-", "");
        var config = new NamespaceConfig(hex);
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
    }

    [Fact]
    public void TestPercentEncodedConfig()
    {
        string raw = "MyCompany.Sdk;sub_alpha=Security;sub_legacy=global::LegacyVendor";
        string escaped = System.Uri.EscapeDataString(raw);
        var config = new NamespaceConfig(escaped);
        Assert.Equal("MyCompany.Sdk", config.RootNamespace);
        Assert.Equal("MyCompany.Sdk.Security", config.ResolveNamespace("sub_alpha", false));
        Assert.Equal("LegacyVendor", config.ResolveNamespace("sub_legacy", false));
    }
}
