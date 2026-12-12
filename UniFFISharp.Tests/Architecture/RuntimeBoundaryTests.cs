using System;
using UniFFISharp.BoltFfi;
using UniFFISharp.Types;
using Xunit;

namespace UniFFISharp.Tests;

public class RuntimeBoundaryTests
{
    [Theory]
    [InlineData("UniFFI", typeof(RustBuffer))]
    [InlineData("BoltFFI", typeof(FfiBuf))]
    public void RuntimeNeedsOnlyItsOwnProtocolAndSharedCode(string engine, Type entry)
    {
        var runtime = IsolatedCompilation.Create("Runtime/Shared", $"Runtime/{engine}");
        Assert.NotNull(runtime.GetTypeByMetadataName(entry.FullName!));
        GeneratedBindings.AssertCompiles(runtime);
    }
}
