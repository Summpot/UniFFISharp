using System.Collections.Generic;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiCodegenAndArbitrationTests
{
    [Fact]
    public void UniFfi_EnumConverter_EmitsSwitchMappingInsteadOfDirectCast()
    {
        var ci = new ComponentInterface
        {
            Namespace = "Sample.Enums",
            CrateName = "sample_enums",
            Enums = new List<EnumMetadata>
            {
                new()
                {
                    Name = "ImageFormat",
                    Shape = EnumShape.Enum,
                    Variants = new List<VariantMetadata>
                    {
                        new() { Name = "Jpeg" },
                        new() { Name = "Png" },
                        new() { Name = "Webp" }
                    }
                }
            }
        };

        string source = CodeGenerator.Generate(ci, "sample_enums");

        Assert.Contains("public enum ImageFormat", source);
        Assert.Contains("Jpeg = 0", source);
        Assert.Contains("Png = 1", source);
        Assert.Contains("Webp = 2", source);

        // Converter should use explicit variant mapping switch rather than direct (int) cast
        Assert.Contains("case ImageFormat.Jpeg: stream.WriteInt32(1); break;", source);
        Assert.Contains("case ImageFormat.Png: stream.WriteInt32(2); break;", source);
        Assert.Contains("case ImageFormat.Webp: stream.WriteInt32(3); break;", source);
        Assert.Contains("1 => ImageFormat.Jpeg,", source);
        Assert.Contains("2 => ImageFormat.Png,", source);
        Assert.Contains("3 => ImageFormat.Webp,", source);
        Assert.DoesNotContain("stream.WriteInt32((int)value)", source);
        Assert.DoesNotContain("(ImageFormat)tag", source);

        GeneratedBindings.AssertCompiles(source);
    }
}
