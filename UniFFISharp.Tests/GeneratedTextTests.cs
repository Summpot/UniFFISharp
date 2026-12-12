using System;
using System.Linq;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class GeneratedTextTests
{
    private static (string Uni, string Bolt) Sources(string docs)
    {
        var uni = new ComponentInterface
        {
            CrateName = "unicode",
            Namespace = "UniText",
            Records =
            {
                new() { Name = "Message", Docstring = docs, Fields =
                {
                    new() { Name = "body", Type = UniFFIType.Primitive(TypeKind.String), Docstring = docs }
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
        Assert.Single(bolt.Fields).DocComment = docs;
        return (CodeGenerator.Generate(uni, "unicode.dll"),
            BoltFfiCodeGenerator.Generate(envelope, "unicode.dll", "BoltText"));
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
}
