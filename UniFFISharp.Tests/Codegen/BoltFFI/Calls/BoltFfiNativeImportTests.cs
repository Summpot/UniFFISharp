using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using UniFFISharp.BoltFfi;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiNativeImportTests
{
    [Fact]
    public void FunctionsInitializersAndMethodsShareSliceAndFutureAbi()
    {
        static BoltFfiFunctionDecl Call(string symbol, bool async, bool factory = false)
        {
            var function = new BoltFfiFunctionDecl
            {
                Symbol = symbol, IsAsync = async, HasError = !factory,
                ReturnType = factory ? BoltFfiType.Class("Session") : BoltFfiType.Primitive(BoltFfiTypeKind.UInt32),
                AsyncPollSymbol = symbol + "_poll", AsyncCompleteSymbol = symbol + "_complete",
                AsyncCancelSymbol = symbol + "_cancel", AsyncFreeSymbol = symbol + "_free"
            };
            function.Name.Parts.Add(symbol);
            function.Parameters.Add(new() { Name = "text", Type = BoltFfiType.Primitive(BoltFfiTypeKind.String) });
            function.Parameters.Add(new() { Name = "flag", Type = BoltFfiType.Primitive(BoltFfiTypeKind.Bool) });
            return function;
        }

        var session = new BoltFfiClassDecl { ReleaseSymbol = "release_session" };
        session.Name.Parts.Add("session");
        session.Initializers.Add(Call("open", false, factory: true));
        session.Initializers.Add(Call("connect", true, factory: true));
        session.Methods.Add(Call("send", false));
        session.Methods.Add(Call("receive", true));
        var library = new BoltFfiMetadataEnvelope();
        library.Package.Name.Parts.Add("transport");
        library.Bindings.Native = new BoltFfiNativeBindings();
        library.Bindings.Native.Decls.Add(new() { Kind = BoltFfiDeclKind.Function, Function = Call("write", false) });
        library.Bindings.Native.Decls.Add(new() { Kind = BoltFfiDeclKind.Function, Function = Call("read", true) });
        library.Bindings.Native.Decls.Add(new() { Kind = BoltFfiDeclKind.Class, Class = session });

        var configs = new Dictionary<string, MethodEmissionConfig>();
        foreach (var name in new[] { "Write", "Read", "Session.Open", "Session.Connect", "Session.Send", "Session.Receive" })
            configs[name] = new MethodEmissionConfig { SuppressGCTransition = true };
        string source = BoltFfiCodeGenerator.Generate(library, "libtransport.so", "Transport", configs);
        var native = GeneratedBindings.Compile(source).GetType("Transport.NativeMethods", true)!;

        void Check(string symbol, Type result, bool suppress, params Type[] parameters)
        {
            var method = native.GetMethod(symbol, BindingFlags.Static | BindingFlags.NonPublic)!;
            var import = method.GetCustomAttribute<DllImportAttribute>()!;
            Assert.Equal(symbol, import.EntryPoint);
            Assert.Equal("transport", import.Value);
            Assert.True(import.ExactSpelling);
            Assert.Equal(CallingConvention.Cdecl, import.CallingConvention);
            Assert.Equal(suppress, method.IsDefined(typeof(SuppressGCTransitionAttribute)));
            Assert.Equal(result, method.ReturnType);
            Assert.Equal(parameters, method.GetParameters().Select(p => p.ParameterType));
        }

        Type handle = typeof(nint), length = typeof(nuint), flag = typeof(byte);
        Type status = typeof(FfiStatus).MakeByRefType(), value = typeof(uint).MakeByRefType();
        Check("write", typeof(FfiBuf), true, handle, length, flag, value);
        Check("read", handle, false, handle, length, flag);
        Check("open", handle, true, handle, length, flag);
        Check("connect", handle, false, handle, length, flag);
        Check("send", typeof(FfiBuf), true, handle, handle, length, flag, value);
        Check("receive", handle, false, handle, handle, length, flag);
        Check("release_session", typeof(void), false, handle);
        foreach (string name in new[] { "read", "connect", "receive" })
        {
            Check(name + "_poll", typeof(sbyte), false, handle, typeof(ulong), handle);
            Check(name + "_cancel", typeof(void), false, handle);
            Check(name + "_free", typeof(void), false, handle);
        }
        Check("connect_complete", handle, false, handle, status);
        Check("read_complete", typeof(FfiBuf), false, handle, status, value);
        Check("receive_complete", typeof(FfiBuf), false, handle, status, value);
    }
}
