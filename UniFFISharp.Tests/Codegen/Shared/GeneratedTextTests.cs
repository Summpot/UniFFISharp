using System;
using System.Linq;
using System.Text;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class GeneratedTextTests
{
    private static (string Uni, string Bolt) Sources(string? docs = null, string? uniDefault = null, string? boltDefault = null,
        string boltNamespace = "BoltText")
    {
        var uni = new ComponentInterface
        {
            CrateName = "unicode",
            Namespace = "UniText",
            Records =
            {
                new() { Name = "Message", Docstring = docs, Fields =
                {
                    new() { Name = "body", Type = UniFFIType.Primitive(TypeKind.String), Docstring = docs, DefaultValue = uniDefault }
                } }
            }
        };
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"unicode"},"bindings":{"Native":{"decls":[
                {"Record":{"Encoded":{"name":"message","fields":[{"key":"body","ty":"String"}]}}}
            ]}}}
            """)!;
        var bolt = Assert.Single(envelope.Bindings.Native!.Decls).Record!;
        bolt.DocComment = docs;
        var field = Assert.Single(bolt.Fields);
        field.DocComment = docs;
        field.DefaultValue = boltDefault;
        return (CodeGenerator.Generate(uni, "unicode.dll"),
            BoltFfiCodeGenerator.Generate(envelope, "unicode.dll", boltNamespace));
    }

    [Theory]
    [InlineData("\r\n")]
    [InlineData("\r")]
    [InlineData("\n")]
    [InlineData("\u0085")]
    [InlineData("\u2028")]
    [InlineData("\u2029")]
    public void EveryDocumentationLineStaysInItsComment(string separator)
    {
        var (uni, bolt) = Sources($"  First line  {separator}{separator}Second line  ");
        foreach (string source in new[] { uni, bolt })
        {
            var comments = source.Split(Environment.NewLine).Select(line => line.TrimStart())
                .Where(line => line.StartsWith("///", StringComparison.Ordinal)).ToArray();
            Assert.Equal(new[]
            {
                "/// <summary>", "/// First line", "/// ", "/// Second line", "/// </summary>",
                "/// <param name=\"Body\">", "/// First line", "/// ", "/// Second line", "/// </param>"
            }, comments);
        }
        GeneratedBindings.AssertCompiles(uni, bolt);
    }

    [Theory]
    [InlineData("A\\B\t\"Q\"\0\r\nC")]
    [InlineData("N\u0085L")]
    [InlineData("L\u2028S")]
    [InlineData("P\u2029S")]
    [InlineData("escaped \\u2028 vs \u2028 raw")]
    public void StringDefaultsRetainTheOriginalValue(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        var reader = new MetadataReader([0, checked((byte)bytes.Length), .. bytes, 42]);
        string literal = reader.ReadLiteral(UniFFIType.Primitive(TypeKind.String))!;
        Assert.Equal(42, reader.ReadUInt8());

        var (uni, raw) = Sources(uniDefault: literal, boltDefault: value);
        var (_, quoted) = Sources(boltDefault: literal, boltNamespace: "QuotedText");
        string escaped = TypeHelper.EscapeStringLiteral(value);
        var compiled = GeneratedBindings.Compile(uni, raw, quoted,
            $"public class Check {{ public const string Text = \"{escaped}\"; }}");
        Assert.Equal(value, compiled.GetType("Check")!.GetField("Text")!.GetRawConstantValue());
        foreach (string ns in new[] { "UniText", "BoltText", "QuotedText" })
        {
            var constructor = Assert.Single(compiled.GetType(ns + ".Message", true)!.GetConstructors());
            Assert.Equal(value, Assert.Single(constructor.GetParameters()).DefaultValue);
        }
    }

    [Fact]
    public void DefaultsAndConstantsAcceptQuotedStringsWithoutReescapingThem()
    {
        const string literal = "\"first\\t\\\"x\\\"\u2029last\"";
        const string expected = "first\t\"x\"\u2029last";
        var uni = new ComponentInterface
        {
            CrateName = "greeting",
            Namespace = "UniText",
            Functions =
            {
                new() { Name = "send", Inputs =
                {
                    new() { Name = "text", Type = UniFFIType.Primitive(TypeKind.String), DefaultValue = literal }
                } }
            }
        };
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"greeting"},"bindings":{"Native":{"decls":[
              {"Constant":{"name":"label","ty":"String"}},
              {"Function":{"name":"send","symbol":"boltffi_send","callable":{"execution":"Sync","returns":{"Void":{}},
                "params":[{"name":"text","plan":{"Direct":{"Primitive":"String"}}}]}}}
            ]}}}
            """)!;
        var decls = envelope.Bindings.Native!.Decls;
        decls[0].Constant!.ValueLiteral = literal;
        Assert.Single(decls[1].Function!.Parameters).DefaultValue = literal;

        var assembly = GeneratedBindings.Compile(CodeGenerator.Generate(uni, "greeting.dll"),
            BoltFfiCodeGenerator.Generate(envelope, "greeting.dll", "BoltText"));
        foreach (string ns in new[] { "UniText", "BoltText" })
        {
            var type = assembly.GetType(ns + ".GreetingMethods", true)!;
            Assert.Equal(expected, Assert.Single(type.GetMethod("Send")!.GetParameters()).DefaultValue);
        }
        var bolt = assembly.GetType("BoltText.GreetingMethods")!;
        Assert.Equal(expected, bolt.GetField("Label")!.GetRawConstantValue());
    }

    [Theory]
    [InlineData("\"a\" +\r\n\"b\"")]
    [InlineData("\"\"\"\n    a\n    \"\"\"")]
    [InlineData("\"\\u2028\"")]
    [InlineData("null")]
    public void ExistingExpressionsKeepTheirSpelling(string literal) =>
        Assert.Equal(literal, TypeHelper.FormatLiteral(literal));
}
