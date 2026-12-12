using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateCallbackLibrarySupport(
        CSharpCodeBuilder cb,
        CallbackInterfaceMetadata cbi,
        string crateNorm,
        Func<string, string>? namespaceResolver = null,
        IReadOnlyList<Arbitration.CallbackImplementationInfo>? callbackImplementations = null)
    {
        string cbiName = TypeHelper.ToPascalCase(cbi.Name);
        string init = new NativeSymbols(crateNorm).InitCallback(cbi.Name);
        string ifaceName = $"I{cbiName}";
        var matchedImplementations = CallbackDispatch.Implementations(callbackImplementations, ifaceName);

        // 1. VTable Struct (UniFFI 0.32 layout: uniffi_free, uniffi_clone first, then method pointers)
        using (cb.Block($"[StructLayout(LayoutKind.Sequential)] public unsafe partial struct UniFfiVTable{cbiName}"))
        {
            cb.AppendLine("public delegate* unmanaged[Cdecl]<ulong, void> uniffiFree;");
            cb.AppendLine("public delegate* unmanaged[Cdecl]<ulong, ulong> uniffiClone;");
            for (int i = 0; i < cbi.Methods.Count; i++)
            {
                var m = cbi.Methods[i];
                var fnTypes = new List<string> { "ulong" };
                foreach (var p in m.Inputs)
                {
                    fnTypes.Add(TypeHelper.ToFfiType(p.Type));
                }
                if (m.IsAsync)
                {
                    fnTypes.Add("IntPtr");
                    fnTypes.Add("ulong");
                    fnTypes.Add("IntPtr");
                }
                else
                {
                    fnTypes.Add("IntPtr");
                    fnTypes.Add("UniffiRustCallStatus*");
                }
                fnTypes.Add("void");
                cb.AppendLine($"public delegate* unmanaged[Cdecl]<{string.Join(", ", fnTypes)}> m{i};");
            }
        }
        cb.AppendLine();

        // 2. Init callback P/Invoke
        Import(cb, init, "void", "IntPtr vtable");

        // 3. Async result structs
        for (int i = 0; i < cbi.Methods.Count; i++)
        {
            var m = cbi.Methods[i];
            if (m.IsAsync)
            {
                string? ffiRet = m.ReturnType != null ? TypeHelper.ToFfiType(m.ReturnType) : null;
                string resultStruct = $"ForeignFutureStruct_{cbiName}_{i}";

                cb.AppendLine("[StructLayout(LayoutKind.Sequential)]");
                using (cb.Block($"public partial struct {resultStruct}"))
                {
                    if (ffiRet != null)
                    {
                        cb.AppendLine($"public {ffiRet} returnValue;");
                    }
                    cb.AppendLine("public UniffiRustCallStatus callStatus;");
                }
                cb.AppendLine();
            }
        }

        // 4. VTable pointer storage
        cb.AppendLine($"private static IntPtr _vtableAlloc_{cbiName} = IntPtr.Zero;");
        cb.AppendLine();

        // 5. Free and Clone callbacks
        cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
        using (cb.Block($"private static void CallbackFree_{cbiName}(ulong handle)"))
        {
            cb.AppendLine($"FfiConverterType{cbiName}.handleMap.Remove(handle);");
        }
        cb.AppendLine();

        cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
        using (cb.Block($"private static ulong CallbackClone_{cbiName}(ulong handle)"))
        {
            cb.AppendLine($"return FfiConverterType{cbiName}.handleMap.TryGet(handle, out var o) && o != null ? FfiConverterType{cbiName}.handleMap.Insert(o) : 0;");
        }
        cb.AppendLine();

        // 6. Method implementations
        for (int i = 0; i < cbi.Methods.Count; i++)
        {
            var m = cbi.Methods[i];
            var ffiParams = new List<string> { "ulong uniffiHandle" };
            foreach (var p in m.Inputs)
            {
                ffiParams.Add($"{TypeHelper.ToFfiType(p.Type)} {TypeHelper.ToCamelCase(p.Name)}");
            }

            string methodName = BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(m.Name), m.IsAsync);

            if (m.IsAsync)
            {
                ffiParams.Add("IntPtr uniffiFutureCallback");
                ffiParams.Add("ulong uniffiCallbackData");
                ffiParams.Add("IntPtr uniffiOutReturn");

                string resultStruct = $"ForeignFutureStruct_{cbiName}_{i}";
                string taskRetType = m.ReturnType != null ? $"Task<{TypeHelper.ToCSharpType(m.ReturnType, crateNorm, namespaceResolver)}>" : "Task";

                cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"private static unsafe void CallbackMethod_{cbiName}_{i}({string.Join(", ", ffiParams)})"))
                {
                    using (cb.Block($"if (!FfiConverterType{cbiName}.handleMap.TryGet(uniffiHandle, out var obj) || obj == null)"))
                    {
                        cb.AppendLine("var pEarlyDropped = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
                        cb.AppendLine("pEarlyDropped->handle = 0;");
                        cb.AppendLine("pEarlyDropped->free = _UniFFIAsync.DroppedCallbackPointer;");
                        cb.AppendLine($"var earlyRet = new {resultStruct}();");
                        cb.AppendLine("earlyRet.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                        using (cb.Block("try"))
                        {
                            cb.AppendLine($"earlyRet.callStatus.error_buf = FfiConverterString.INSTANCE.Lower($\"No callback found for handle {{uniffiHandle}}\");");
                        }
                        using (cb.Block("catch")) { }
                        cb.AppendLine($"((delegate* unmanaged[Cdecl]<ulong, {resultStruct}, void>)uniffiFutureCallback)(uniffiCallbackData, earlyRet);");
                        cb.AppendLine("return;");
                    }
                    cb.AppendLine();

                    string callArgsJoined = string.Join(", ", CallbackArguments(cb, m, crateNorm, namespaceResolver));
                    cb.AppendLine($"{taskRetType} callbackTask;");
                    using (cb.Block("try"))
                    {
                        if (matchedImplementations.Length > 0)
                        {
                            for (int implIdx = 0; implIdx < matchedImplementations.Length; implIdx++)
                            {
                                string prefix = implIdx == 0 ? "if" : "else if";
                                cb.AppendLine($"{prefix} (obj is {matchedImplementations[implIdx]} direct{implIdx})");
                                using (cb.Block(""))
                                {
                                    cb.AppendLine($"callbackTask = direct{implIdx}.{methodName}({callArgsJoined});");
                                }
                            }
                            using (cb.Block("else"))
                            {
                                cb.AppendLine($"callbackTask = obj.{methodName}({callArgsJoined});");
                            }
                        }
                        else
                        {
                            cb.AppendLine($"callbackTask = obj.{methodName}({callArgsJoined});");
                        }
                    }
                    if (m.Throws != null)
                    {
                        using (cb.Block($"catch ({TypeHelper.ToCSharpType(m.Throws, crateNorm, namespaceResolver)} syncEx)"))
                        {
                            cb.AppendLine("var pSyncErrDrop = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
                            cb.AppendLine("pSyncErrDrop->handle = 0;");
                            cb.AppendLine("pSyncErrDrop->free = _UniFFIAsync.DroppedCallbackPointer;");
                            cb.AppendLine($"var syncErrRet = new {resultStruct}();");
                            using (cb.Block("try"))
                            {
                                cb.AppendLine("syncErrRet.callStatus.code = UniffiCallbackResponseStatus.ERROR;");
                                cb.AppendLine($"syncErrRet.callStatus.error_buf = {TypeHelper.ConverterInstance(m.Throws, crateNorm, namespaceResolver)}.Lower(syncEx);");
                            }
                            using (cb.Block("catch"))
                            {
                                cb.AppendLine("syncErrRet.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                            }
                            cb.AppendLine($"((delegate* unmanaged[Cdecl]<ulong, {resultStruct}, void>)uniffiFutureCallback)(uniffiCallbackData, syncErrRet);");
                            cb.AppendLine("return;");
                        }
                    }
                    using (cb.Block("catch (Exception syncEx)"))
                    {
                        cb.AppendLine("var pSyncExDrop = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
                        cb.AppendLine("pSyncExDrop->handle = 0;");
                        cb.AppendLine("pSyncExDrop->free = _UniFFIAsync.DroppedCallbackPointer;");
                        cb.AppendLine($"var syncExRet = new {resultStruct}();");
                        cb.AppendLine("syncExRet.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                        using (cb.Block("try"))
                        {
                            cb.AppendLine("syncExRet.callStatus.error_buf = FfiConverterString.INSTANCE.Lower(syncEx.Message);");
                        }
                        using (cb.Block("catch")) { }
                        cb.AppendLine($"((delegate* unmanaged[Cdecl]<ulong, {resultStruct}, void>)uniffiFutureCallback)(uniffiCallbackData, syncExRet);");
                        cb.AppendLine("return;");
                    }
                    cb.AppendLine();

                    // Fast path when callback completed synchronously
                    using (cb.Block("if (callbackTask.IsCompleted)"))
                    {
                        cb.AppendLine("var pSyncDrop = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
                        cb.AppendLine("pSyncDrop->handle = 0;");
                        cb.AppendLine("pSyncDrop->free = _UniFFIAsync.DroppedCallbackPointer;");
                        cb.AppendLine($"var syncRet = new {resultStruct}();");
                        using (cb.Block("try"))
                        {
                            if (m.ReturnType == null)
                            {
                                cb.AppendLine("callbackTask.GetAwaiter().GetResult();");
                            }
                            else
                            {
                                cb.AppendLine("var result = callbackTask.GetAwaiter().GetResult();");
                                string loweredExpr = TypeHelper.IsFfiPrimitive(m.ReturnType) ? "result" : $"{TypeHelper.ConverterInstance(m.ReturnType, crateNorm, namespaceResolver)}.Lower(result)";
                                cb.AppendLine($"syncRet.returnValue = {loweredExpr};");
                            }
                            cb.AppendLine("syncRet.callStatus.code = UniffiCallbackResponseStatus.SUCCESS;");
                        }
                        if (m.Throws != null)
                        {
                            using (cb.Block($"catch ({TypeHelper.ToCSharpType(m.Throws, crateNorm, namespaceResolver)} ex)"))
                            {
                                using (cb.Block("try"))
                                {
                                    cb.AppendLine("syncRet.callStatus.code = UniffiCallbackResponseStatus.ERROR;");
                                    cb.AppendLine($"syncRet.callStatus.error_buf = {TypeHelper.ConverterInstance(m.Throws, crateNorm, namespaceResolver)}.Lower(ex);");
                                }
                                using (cb.Block("catch"))
                                {
                                    cb.AppendLine("syncRet.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                                }
                            }
                        }
                        using (cb.Block("catch (Exception ex)"))
                        {
                            cb.AppendLine("syncRet.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                            using (cb.Block("try"))
                            {
                                cb.AppendLine("syncRet.callStatus.error_buf = FfiConverterString.INSTANCE.Lower(ex.Message);");
                            }
                            using (cb.Block("catch")) { }
                        }
                        cb.AppendLine($"((delegate* unmanaged[Cdecl]<ulong, {resultStruct}, void>)uniffiFutureCallback)(uniffiCallbackData, syncRet);");
                        cb.AppendLine("return;");
                    }
                    cb.AppendLine();

                    // Async continuation path: allocate handle without CancellationTokenSource or Task.Run
                    cb.AppendLine("var futureHandle = new UniffiForeignFutureHandle();");
                    cb.AppendLine("var foreignHandle = _UniFFIAsync.ForeignFuturesMap.Insert(futureHandle);");
                    using (cb.Block("unsafe"))
                    {
                        cb.AppendLine("var pDropped = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
                        cb.AppendLine("pDropped->handle = foreignHandle;");
                        cb.AppendLine("pDropped->free = _UniFFIAsync.DroppedCallbackPointer;");
                    }
                    cb.AppendLine($"CompleteAsyncCallback_{cbiName}_{i}(callbackTask, futureHandle, foreignHandle, uniffiFutureCallback, uniffiCallbackData);");
                }
                cb.AppendLine();

                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"private static async void CompleteAsyncCallback_{cbiName}_{i}({taskRetType} callbackTask, UniffiForeignFutureHandle futureHandle, ulong foreignHandle, IntPtr uniffiFutureCallback, ulong uniffiCallbackData)"))
                {
                    using (cb.Block("try"))
                    {
                        cb.AppendLine($"var ret = new {resultStruct}();");
                        using (cb.Block("try"))
                        {
                            if (m.ReturnType == null)
                            {
                                cb.AppendLine("await callbackTask.ConfigureAwait(false);");
                            }
                            else
                            {
                                cb.AppendLine("var result = await callbackTask.ConfigureAwait(false);");
                                string loweredExpr = TypeHelper.IsFfiPrimitive(m.ReturnType) ? "result" : $"{TypeHelper.ConverterInstance(m.ReturnType, crateNorm, namespaceResolver)}.Lower(result)";
                                cb.AppendLine($"ret.returnValue = {loweredExpr};");
                            }
                            cb.AppendLine("ret.callStatus.code = UniffiCallbackResponseStatus.SUCCESS;");
                        }
                        if (m.Throws != null)
                        {
                            using (cb.Block($"catch ({TypeHelper.ToCSharpType(m.Throws, crateNorm, namespaceResolver)} ex)"))
                            {
                                using (cb.Block("try"))
                                {
                                    cb.AppendLine("ret.callStatus.code = UniffiCallbackResponseStatus.ERROR;");
                                    cb.AppendLine($"ret.callStatus.error_buf = {TypeHelper.ConverterInstance(m.Throws, crateNorm, namespaceResolver)}.Lower(ex);");
                                }
                                using (cb.Block("catch"))
                                {
                                    cb.AppendLine("ret.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                                }
                            }
                        }
                        using (cb.Block("catch (OperationCanceledException) when (futureHandle.IsDropped)"))
                        {
                            cb.AppendLine("return;");
                        }
                        using (cb.Block("catch (Exception ex)"))
                        {
                            cb.AppendLine("ret.callStatus.code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                            using (cb.Block("try"))
                            {
                                cb.AppendLine("ret.callStatus.error_buf = FfiConverterString.INSTANCE.Lower(ex.Message);");
                            }
                            using (cb.Block("catch")) { }
                        }

                        using (cb.Block("if (futureHandle.TryClaimCallback())"))
                        {
                            using (cb.Block("unsafe"))
                            {
                                cb.AppendLine($"((delegate* unmanaged[Cdecl]<ulong, {resultStruct}, void>)uniffiFutureCallback)(uniffiCallbackData, ret);");
                            }
                        }
                    }
                    using (cb.Block("catch"))
                    {
                    }
                    using (cb.Block("finally"))
                    {
                        cb.AppendLine("_UniFFIAsync.ForeignFuturesMap.Remove(foreignHandle, out _);");
                        cb.AppendLine("futureHandle.Dispose();");
                    }
                }
                cb.AppendLine();
            }
            else
            {
                ffiParams.Add("IntPtr uniffiOutReturn");
                ffiParams.Add("UniffiRustCallStatus* callStatus");

                var devirtParams = new List<string> { $"{ifaceName} target" };
                for (int argIdx = 0; argIdx < m.Inputs.Count; argIdx++)
                {
                    devirtParams.Add($"{TypeHelper.ToCSharpType(m.Inputs[argIdx].Type, crateNorm, namespaceResolver)} {TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(m.Inputs[argIdx].Name))}");
                }
                if (m.ReturnType != null)
                {
                    devirtParams.Add($"ref {TypeHelper.ToCSharpType(m.ReturnType, crateNorm, namespaceResolver)} result");
                }
                devirtParams.Add("ref bool handled");
                cb.AppendLine($"static partial void TryDevirtualize_{cbiName}_{i}({string.Join(", ", devirtParams)});");
                cb.AppendLine();

                cb.AppendLine("[UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]");
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"private static unsafe void CallbackMethod_{cbiName}_{i}({string.Join(", ", ffiParams)})"))
                {
                    using (cb.Block($"if (!FfiConverterType{cbiName}.handleMap.TryGet(uniffiHandle, out var obj) || obj == null)"))
                    {
                        cb.AppendLine("callStatus->code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                        cb.AppendLine($"callStatus->error_buf = FfiConverterString.INSTANCE.Lower($\"No callback found for handle {{uniffiHandle}}\");");
                        cb.AppendLine("return;");
                    }
                    using (cb.Block("try"))
                    {
                        var callArgs = CallbackArguments(cb, m, crateNorm, namespaceResolver);
                        string callArgsJoined = string.Join(", ", callArgs);
                        if (m.ReturnType == null)
                        {
                            cb.AppendLine("bool handled = false;");
                            string devirtArgs = callArgs.Count > 0 ? $"obj, {callArgsJoined}, ref handled" : "obj, ref handled";
                            cb.AppendLine($"TryDevirtualize_{cbiName}_{i}({devirtArgs});");
                            using (cb.Block("if (!handled)"))
                            {
                                if (matchedImplementations.Length > 0)
                                {
                                    for (int implIdx = 0; implIdx < matchedImplementations.Length; implIdx++)
                                    {
                                        string prefix = implIdx == 0 ? "if" : "else if";
                                        cb.AppendLine($"{prefix} (obj is {matchedImplementations[implIdx]} direct{implIdx}) direct{implIdx}.{methodName}({callArgsJoined});");
                                    }
                                    cb.AppendLine($"else obj.{methodName}({callArgsJoined});");
                                }
                                else
                                {
                                    cb.AppendLine($"obj.{methodName}({callArgsJoined});");
                                }
                            }
                        }
                        else
                        {
                            string csRetType = TypeHelper.ToCSharpType(m.ReturnType, crateNorm, namespaceResolver);
                            cb.AppendLine("bool handled = false;");
                            cb.AppendLine($"{csRetType} res = default!;");
                            string devirtArgs = callArgs.Count > 0 ? $"obj, {callArgsJoined}, ref res, ref handled" : "obj, ref res, ref handled";
                            cb.AppendLine($"TryDevirtualize_{cbiName}_{i}({devirtArgs});");
                            using (cb.Block("if (!handled)"))
                            {
                                if (matchedImplementations.Length > 0)
                                {
                                    for (int implIdx = 0; implIdx < matchedImplementations.Length; implIdx++)
                                    {
                                        string prefix = implIdx == 0 ? "if" : "else if";
                                        cb.AppendLine($"{prefix} (obj is {matchedImplementations[implIdx]} direct{implIdx}) res = direct{implIdx}.{methodName}({callArgsJoined});");
                                    }
                                    cb.AppendLine($"else res = obj.{methodName}({callArgsJoined});");
                                }
                                else
                                {
                                    cb.AppendLine($"res = obj.{methodName}({callArgsJoined});");
                                }
                            }
                            string ffiRet = TypeHelper.ToFfiType(m.ReturnType);
                            string loweredExpr = TypeHelper.IsFfiPrimitive(m.ReturnType) ? "res" : $"{TypeHelper.ConverterInstance(m.ReturnType, crateNorm, namespaceResolver)}.Lower(res)";
                            using (cb.Block("unsafe"))
                            {
                                cb.AppendLine($"*({ffiRet}*)uniffiOutReturn.ToPointer() = {loweredExpr};");
                            }
                        }
                        cb.AppendLine("callStatus->code = UniffiCallbackResponseStatus.SUCCESS;");
                    }
                    if (m.Throws != null)
                    {
                        using (cb.Block($"catch ({TypeHelper.ToCSharpType(m.Throws, crateNorm, namespaceResolver)} ex)"))
                        {
                            cb.AppendLine("callStatus->code = UniffiCallbackResponseStatus.ERROR;");
                            cb.AppendLine($"callStatus->error_buf = {TypeHelper.ConverterInstance(m.Throws, crateNorm, namespaceResolver)}.Lower(ex);");
                        }
                    }
                    using (cb.Block("catch (Exception ex)"))
                    {
                        cb.AppendLine("callStatus->code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                        cb.AppendLine("callStatus->error_buf = FfiConverterString.INSTANCE.Lower(ex.Message);");
                    }
                }
                cb.AppendLine();
            }
        }

        // 7. Registration method
        using (cb.Block($"public static unsafe void RegisterCallback_{cbiName}()"))
        {
            using (cb.Block($"if (_vtableAlloc_{cbiName} != IntPtr.Zero)"))
            {
                cb.AppendLine("return;");
            }
            using (cb.Block("try"))
            {
                using (cb.Block($"var vtable = new UniFfiVTable{cbiName}", ";"))
                {
                    cb.AppendLine($"uniffiFree = &CallbackFree_{cbiName},");
                    cb.AppendLine($"uniffiClone = &CallbackClone_{cbiName},");
                    for (int i = 0; i < cbi.Methods.Count; i++)
                    {
                        cb.AppendLine($"m{i} = &CallbackMethod_{cbiName}_{i},");
                    }
                }

                cb.AppendLine($"_vtableAlloc_{cbiName} = Marshal.AllocHGlobal(sizeof(UniFfiVTable{cbiName}));");
                cb.AppendLine($"*(UniFfiVTable{cbiName}*)_vtableAlloc_{cbiName} = vtable;");
                cb.AppendLine($"{init}(_vtableAlloc_{cbiName});");
            }
            using (cb.Block("catch (EntryPointNotFoundException)"))
            {
                cb.AppendLine($"// Callback interface {cbiName} init symbol omitted; ignored.");
            }
        }
        cb.AppendLine();
    }

    private static List<string> CallbackArguments(CSharpCodeBuilder cb, TraitMethodMetadata method,
        string crate, Func<string, string>? resolve)
    {
        var arguments = new List<string>();
        foreach (var input in method.Inputs)
        {
            string argument = TypeHelper.ToCamelCase(input.Name);
            if (!TypeHelper.IsFfiPrimitive(input.Type))
            {
                string lift = $"{TypeHelper.ConverterInstance(input.Type, crate, resolve)}.Lift({argument})";
                if (method.IsAsync) argument = lift;
                else
                {
                    // Lift may consume a RustBuffer. A partial hook that declines
                    // the call and the subsequent implementation share one value.
                    argument = $"__uniffiArg{arguments.Count}";
                    cb.AppendLine($"var {argument} = {lift};");
                }
            }
            arguments.Add(argument);
        }
        return arguments;
    }

    private static void GenerateCallbackInterface(CSharpCodeBuilder cb, CallbackInterfaceMetadata cbi, string crateNorm, Func<string, string>? namespaceResolver = null)
    {
        string cbiName = TypeHelper.ToPascalCase(cbi.Name);
        string ifaceName = "I" + cbiName;

        // Interface definition
        var calls = new ManagedCalls(crateNorm, namespaceResolver);
        AppendDocComment(cb, cbi.Docstring);
        using (cb.Block($"public partial interface {ifaceName}"))
        {
            foreach (var m in cbi.Methods)
            {
                AppendCallDocs(cb, m.Docstring, m.Inputs);
                var signature = calls.Signature(m.Name, m.Inputs, m.ReturnType, m.IsAsync, callback: true);
                cb.AppendLine($"{signature.Declaration};");
            }
        }
        cb.AppendLine();

        // Converter
        using (cb.Block($"public sealed partial class FfiConverterType{cbiName} : FfiConverter<{ifaceName}, ulong>"))
        {
            cb.AppendLine($"public static readonly FfiConverterType{cbiName} INSTANCE = new();");
            cb.AppendLine($"public static readonly ConcurrentHandleMap<{ifaceName}> handleMap = new();");
            cb.AppendLine();
            using (cb.Block($"static FfiConverterType{cbiName}()"))
            {
                cb.AppendLine($"_UniFFILib.RegisterCallback_{cbiName}();");
            }
            cb.AppendLine();
            cb.AppendLine($"public override ulong Lower({ifaceName} value) => handleMap.Insert(value);");
            cb.AppendLine($"public override {ifaceName} Lift(ulong value) => handleMap.Get(value);");
            cb.AppendLine($"public override int AllocationSize({ifaceName} value) => 8;");
            cb.AppendLine($"public override void Write({ifaceName} value, ref BigEndianStream stream) => stream.WriteOwnedHandle(Lower(value), static h => handleMap.Remove(h));");
            cb.AppendLine($"public override {ifaceName} Read(ref BigEndianStream stream) => Lift(stream.ReadUInt64());");
        }
        cb.AppendLine();
    }
}
