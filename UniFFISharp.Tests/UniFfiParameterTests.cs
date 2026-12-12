using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiParameterTests
{
    private static readonly string[] Raw = ["status", "res", "ptr", "self_ptr", "future_handle", "cancellation_token", "class"];
    private static readonly string[] Names = ["status", "res", "ptr", "selfPtr", "futureHandle", "cancellationToken", "class"];
    private static readonly UniFFIType Integer = UniFFIType.Primitive(TypeKind.Int32);

    private static List<FnParamMetadata> Inputs() =>
        Raw.Select(name => new FnParamMetadata { Name = name, Type = Integer }).ToList();

    [Fact]
    public void OutOfOrderNamedArgumentsReachTheOriginalNativeSlots()
    {
        var component = new ComponentInterface
        {
            CrateName = "sample",
            Functions = { new FnMetadata { Name = "read", Inputs = Inputs(), ReturnType = Integer } }
        };
        string source = GeneratedBindings.WithoutImports(CodeGenerator.Generate(component, "test.dll"), 4);
        var assembly = GeneratedBindings.Compile(source, """
            using System;
            using UniFFISharp.Types;
            namespace Sample;
            internal static partial class _UniFFILib_sample
            {
                private static uint ffi_sample_uniffi_contract_version() => 0;
                private static RustBuffer ffi_sample_rustbuffer_alloc(ulong size, ref UniffiRustCallStatus s) => throw new Exception();
                private static void ffi_sample_rustbuffer_free(RustBuffer value, ref UniffiRustCallStatus s) => throw new Exception();
                internal static int uniffi_sample_fn_func_read(int a, int b, int c, int d, int e, int f, int g, ref UniffiRustCallStatus s)
                    => a * 1000000 + b * 100000 + c * 10000 + d * 1000 + e * 100 + f * 10 + g;

                public static int Invoke() => SampleMethods.Read(@class: 7, ptr: 3, status: 1, cancellationToken: 6,
                    futureHandle: 5, res: 2, selfPtr: 4);
            }
            """);
        var method = assembly.GetType("Sample._UniFFILib_sample", true)!.GetMethod("Invoke")!;
        Assert.Equal(1234567, method.Invoke(null, null));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PublicNamesAreIndependentOfCallTemporariesAndImplicitParameters(bool async)
    {
        var component = new ComponentInterface
        {
            CrateName = "sample",
            Functions = { new FnMetadata { Name = "read", Inputs = Inputs(), IsAsync = async, ReturnType = Integer } },
            Objects =
            {
                new ObjectMetadata
                {
                    Name = "session",
                    Constructors =
                    {
                        new ConstructorMetadata { Name = "new", Inputs = Inputs(), IsAsync = async },
                        new ConstructorMetadata { Name = "open", Inputs = Inputs(), IsAsync = async }
                    },
                    Methods = { new MethodMetadata { Name = "read", Inputs = Inputs(), IsAsync = async, ReturnType = Integer } }
                }
            }
        };
        var assembly = GeneratedBindings.Compile(CodeGenerator.Generate(component, "test.dll"));
        string suffix = async ? "Async" : "";
        var session = assembly.GetType("Sample.Session", true)!;
        var methods = new MethodBase[]
        {
            assembly.GetType("Sample.SampleMethods", true)!.GetMethod("Read" + suffix)!,
            assembly.GetType("Sample.ISession", true)!.GetMethod("Read" + suffix)!,
            session.GetMethod("Read" + suffix)!,
            session.GetMethod("Open" + suffix)!,
            async ? session.GetMethod("SessionAsync")! : Assert.Single(session.GetConstructors())
        };
        foreach (var method in methods)
        {
            var args = method.GetParameters();
            Assert.Equal(Names, args.Take(Names.Length).Select(p => p.Name));
            Assert.All(args.Take(Names.Length), p => Assert.Equal(typeof(int), p.ParameterType));
            Assert.Equal(Names.Length + (async ? 1 : 0), args.Length);
            if (async)
            {
                Assert.Equal(typeof(CancellationToken), args[^1].ParameterType);
                Assert.True(args[^1].HasDefaultValue);
                Assert.DoesNotContain(args[^1].Name, Names);
            }
        }

        var native = assembly.GetType("Sample._UniFFILib_sample", true)!;
        var import = native.GetMethod("uniffi_sample_fn_method_session_read")!.GetParameters();
        Assert.Equal(typeof(IntPtr), import[0].ParameterType);
        Assert.Equal(Names, import.Skip(1).Take(Names.Length).Select(p => p.Name));
        Assert.Equal(Names.Length + (async ? 1 : 2), import.Length);
        Assert.Equal(import.Length, import.Select(p => p.Name).Distinct().Count());
        Assert.Equal(Raw, component.Functions[0].Inputs.Select(p => p.Name));
    }
}
