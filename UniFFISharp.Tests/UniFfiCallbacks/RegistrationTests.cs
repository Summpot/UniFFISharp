using System;
using System.Reflection;
using System.Runtime.InteropServices;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class RegistrationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedRegistrationReleasesOnlyTheUnpublishedTable(bool omitted)
    {
        var ci = new ComponentInterface
        {
            CrateName = "demo", Namespace = "Demo",
            CallbackInterfaces = [new() { Name = "sink" }]
        };
        string source = CodeGenerator.Generate(ci, "demo.dll");
        var assembly = GeneratedBindings.Compile(source, VTableAllocations.Source);
        var register = assembly.GetType("Demo._UniFFILib_demo", true)!.GetMethod("RegisterCallback_Sink")!;
        int attempts = 0;
        NativeLibrary.SetDllImportResolver(assembly, (_, _, _) =>
        {
            // The optional contract version check is the first call.
            if (++attempts == 1 || omitted) throw new EntryPointNotFoundException();
            throw new DllNotFoundException();
        });

        if (omitted)
        {
            register.Invoke(null, null);
            register.Invoke(null, null);
        }
        else
        {
            var failure = Assert.Throws<TargetInvocationException>(() => register.Invoke(null, null));
            var init = Assert.IsType<TypeInitializationException>(failure.InnerException);
            Assert.IsType<DllNotFoundException>(init.InnerException);
        }

        Assert.Equal(2, attempts);
        Assert.Equal(0, VTableAllocations.Outstanding(assembly));
    }
}
