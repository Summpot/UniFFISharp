using UniFFISharp.Generator;
using UniFFISharp.Generator.Codegen;
using Xunit;

namespace UniFFISharp.Tests;

public class BindingNameTests
{
    [Theory]
    [InlineData("get_value", "GetValue", "getValue")]
    [InlineData("class", "Class", "@class")]
    [InlineData("3-d", "_3D", "_3D")]
    [InlineData("a::B.C", "A::B.C", "a::B.C")]
    [InlineData("_", "Item", "item")]
    public void PublicHelpersAndMatchingUseTheSameSpelling(string raw, string pascal, string camel)
    {
        Assert.Equal(pascal, BindingNames.ToPascalCase(raw));
        Assert.Equal(pascal, TypeHelper.ToPascalCase(raw));
        Assert.Equal(camel, TypeHelper.ToCamelCase(raw));
    }

    [Theory]
    [InlineData("Read", false, "Read")]
    [InlineData("Read", true, "ReadAsync")]
    [InlineData("ReadAsync", true, "ReadAsync")]
    [InlineData("ReadASYNC", true, "ReadASYNCAsync")]
    public void SuffixIsCaseSensitiveAndAddedOnce(string name, bool async, string expected)
    {
        Assert.Equal(expected, BindingNames.WithAsyncSuffix(name, async));
    }
}
