using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Types;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiNativeImportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FunctionsConstructorsAndMethodsUseTheSameImportRules(bool skipChecksums)
    {
        var value = UniFFIType.Primitive(TypeKind.Int32);
        var input = new FnParamMetadata { Name = "some_value", Type = value };
        var component = new ComponentInterface
        {
            CrateName = "geo-core", Namespace = "Geo",
            Functions =
            {
                new FnMetadata { Name = "get_value", Inputs = { input }, ReturnType = value, Checksum = 23 },
                new FnMetadata { Name = "get_later", IsAsync = true, Inputs = { input }, ReturnType = value },
                new FnMetadata { Name = "reset", IsAsync = true }
            },
            Objects =
            {
                new ObjectMetadata
                {
                    Name = "counter",
                    Constructors =
                    {
                        new ConstructorMetadata { Name = "new", Inputs = { input } },
                        new ConstructorMetadata { Name = "open", IsAsync = true }
                    },
                    Methods =
                    {
                        new MethodMetadata { Name = "set_value", Inputs = { input } },
                        new MethodMetadata { Name = "read", IsAsync = true, ReturnType = value },
                        new MethodMetadata { Name = "tick", IsAsync = true, Inputs = { input } }
                    }
                }
            }
        };
        var configs = new Dictionary<string, MethodEmissionConfig>();
        foreach (var key in new[] { "get_value", "GetLater", "Reset", "Counter.Counter", "Counter.Open", "SetValue", "Counter.Read", "Counter.Tick" })
            configs[key] = new() { SuppressGCTransition = true };
        configs["Counter.SetValue"] = new();
        var source = CodeGenerator.Generate(component, "geo_core.dll", null,
            new CodeGeneratorOptions { MethodConfigs = configs, SkipChecksums = skipChecksums });
        var native = GeneratedBindings.Compile(source).GetType("Geo._UniFFILib_geo_core", true)!;

        void Check(string symbol, Type result, bool suppress, params Type[] parameters)
        {
            var method = native.GetMethod(symbol, BindingFlags.Public | BindingFlags.Static)!;
            var import = method.GetCustomAttribute<DllImportAttribute>()!;
            Assert.Equal(symbol, import.EntryPoint);
            Assert.Equal("geo_core", import.Value);
            Assert.Equal(CallingConvention.Cdecl, import.CallingConvention);
            Assert.Equal(suppress, method.IsDefined(typeof(SuppressGCTransitionAttribute)));
            Assert.Equal(result, method.ReturnType);
            Assert.Equal(parameters, method.GetParameters().Select(p => p.ParameterType));
        }

        Type ptr = typeof(IntPtr), future = typeof(ulong), status = typeof(UniffiRustCallStatus).MakeByRefType();
        Check("uniffi_geo_core_fn_func_get_value", typeof(int), true, typeof(int), status);
        Check("uniffi_geo_core_fn_func_get_later", future, false, typeof(int));
        Check("uniffi_geo_core_fn_func_reset", future, false);
        Check("uniffi_geo_core_fn_constructor_counter_new", ptr, true, typeof(int), status);
        Check("uniffi_geo_core_fn_constructor_counter_open", future, false);
        Check("uniffi_geo_core_fn_method_counter_set_value", typeof(void), true, ptr, typeof(int), status);
        Check("uniffi_geo_core_fn_method_counter_read", future, false, ptr);
        Check("uniffi_geo_core_fn_method_counter_tick", future, false, ptr, typeof(int));
        Check("uniffi_geo_core_fn_clone_counter", ptr, true, ptr, status);
        Check("uniffi_geo_core_fn_free_counter", typeof(void), false, ptr, status);
        if (skipChecksums) Assert.DoesNotContain("uniffi_geo_core_checksum_func_get_value", source);
        else Check("uniffi_geo_core_checksum_func_get_value", typeof(ushort), true);
        foreach (var (suffix, result) in new[] { ("i32", typeof(int)), ("void", typeof(void)), ("u64", ptr) })
        {
            Check("ffi_geo_core_rust_future_poll_" + suffix, typeof(void), false, future, ptr, typeof(ulong));
            Check("ffi_geo_core_rust_future_cancel_" + suffix, typeof(void), false, future);
            Check("ffi_geo_core_rust_future_complete_" + suffix, result, false, future, status);
            Check("ffi_geo_core_rust_future_free_" + suffix, typeof(void), false, future);
        }
    }
}
