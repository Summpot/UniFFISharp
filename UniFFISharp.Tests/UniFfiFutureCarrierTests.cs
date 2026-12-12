using System.Reflection;
using System.Runtime.InteropServices;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiFutureCarrierTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BooleanAndSignedByteShareOneNativeFuture(bool includeSignedByte)
    {
        var boolean = UniFFIType.Primitive(TypeKind.Boolean);
        var component = new ComponentInterface
        {
            CrateName = "flags", Namespace = "Flags",
            Functions = { new() { Name = "invert", IsAsync = true, ReturnType = boolean } },
            Objects =
            {
                new()
                {
                    Name = "flag",
                    Methods = { new() { Name = "is_set", IsAsync = true, ReturnType = boolean } }
                }
            }
        };
        if (includeSignedByte)
            component.Functions.Add(new() { Name = "echo", IsAsync = true, ReturnType = UniFFIType.Primitive(TypeKind.Int8) });

        var source = CodeGenerator.Generate(component, "flags.dll");
        var library = GeneratedBindings.Compile(source).GetType("Flags._UniFFILib_flags", true)!;
        Assert.DoesNotContain("rust_future_complete_rust_buffer", source);
        foreach (var operation in new[] { "poll", "cancel", "complete", "free" })
        {
            string symbol = $"ffi_flags_rust_future_{operation}_i8";
            var method = Assert.Single(library.GetMethods(), m => m.Name == symbol);
            Assert.Equal(symbol, method.GetCustomAttribute<DllImportAttribute>()!.EntryPoint);
            Assert.Equal(operation == "complete" ? typeof(sbyte) : typeof(void), method.ReturnType);
        }

        // Preserve the original public type helpers for callers inspecting models.
        Assert.Equal("rust_buffer", TypeHelper.FutureSuffix(boolean));
        Assert.Equal("RustBuffer", TypeHelper.FutureCompleteFfiType(boolean));
    }
}
