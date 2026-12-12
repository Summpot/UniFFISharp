using System;
using System.Reflection;
using System.Runtime.InteropServices;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiCallbackLifetimeTests
{
    private static Assembly MissingExport(bool register)
    {
        var callback = new BoltFfiCallbackDecl
        {
            Name = new() { Parts = { "sink" } },
            RegisterSymbol = register ? "register_sink" : "",
            CreateHandleSymbol = "create_sink"
        };
        var native = new BoltFfiNativeBindings { Decls = { new() { Kind = BoltFfiDeclKind.Callback, Callback = callback } } };
        var source = BoltFfiCodeGenerator.Generate(new() { Bindings = new() { Native = native } }, "demo.dll", "Demo");
        var assembly = GeneratedBindings.Compile(source, VTableAllocations.Source, """
            using System;
            namespace Demo;

            public sealed class Sink : ISink
            {
                public static WeakReference Attempt()
                {
                    var target = new Sink();
                    try { SinkBridge.Create(target); }
                    catch (EntryPointNotFoundException) { return new WeakReference(target); }
                    throw new Exception("Expected a missing export");
                }
            }
            """);
        NativeLibrary.SetDllImportResolver(assembly, (_, _, _) => throw new EntryPointNotFoundException());
        return assembly;
    }

    [Fact]
    public void FailedRegistrationReleasesTheUnpublishedTable()
    {
        var assembly = MissingExport(register: true);
        var method = assembly.GetType("Demo.Sink", true)!.GetMethod("Attempt")!;
        var failure = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, null));
        var init = Assert.IsType<TypeInitializationException>(failure.InnerException);
        Assert.IsType<EntryPointNotFoundException>(init.InnerException);
        Assert.Equal(0, VTableAllocations.Outstanding(assembly));
    }

    [Fact]
    public void FailedNativeHandleCreationDoesNotRootTheManagedTarget()
    {
        var assembly = MissingExport(register: false);
        var method = assembly.GetType("Demo.Sink", true)!.GetMethod("Attempt")!;
        var weak = Assert.IsType<WeakReference>(method.Invoke(null, null));
        GC.Collect();
        Assert.False(weak.IsAlive);
    }
}
