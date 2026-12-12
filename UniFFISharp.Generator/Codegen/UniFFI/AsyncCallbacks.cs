namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private sealed partial class CallbackEmitter
    {
        internal void EmitAsync(CallbackSlot slot)
        {
            var m = slot.Method;
            string resultStruct = slot.ResultStruct;
            string taskRetType = m.ReturnType != null ? $"Task<{ManagedType(m.ReturnType)}>" : "Task";

            using (slot.BeginImplementation(cb))
            {
                using (cb.Block($"if (!FfiConverterType{callback}.handleMap.TryGet(uniffiHandle, out var obj) || obj == null)"))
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

                cb.AppendLine($"{taskRetType} callbackTask;");
                using (cb.Block("try"))
                    Dispatch(m, Arguments(m), "callbackTask = ");
                if (m.Throws != null)
                {
                    using (cb.Block($"catch ({ManagedType(m.Throws)} syncEx)"))
                    {
                        cb.AppendLine("var pSyncErrDrop = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
                        cb.AppendLine("pSyncErrDrop->handle = 0;");
                        cb.AppendLine("pSyncErrDrop->free = _UniFFIAsync.DroppedCallbackPointer;");
                        cb.AppendLine($"var syncErrRet = new {resultStruct}();");
                        using (cb.Block("try"))
                        {
                            cb.AppendLine("syncErrRet.callStatus.code = UniffiCallbackResponseStatus.ERROR;");
                            cb.AppendLine($"syncErrRet.callStatus.error_buf = {Converter(m.Throws)}.Lower(syncEx);");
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
                            string loweredExpr = Lower(m.ReturnType, "result");
                            cb.AppendLine($"syncRet.returnValue = {loweredExpr};");
                        }
                        cb.AppendLine("syncRet.callStatus.code = UniffiCallbackResponseStatus.SUCCESS;");
                    }
                    if (m.Throws != null)
                    {
                        using (cb.Block($"catch ({ManagedType(m.Throws)} ex)"))
                        {
                            using (cb.Block("try"))
                            {
                                cb.AppendLine("syncRet.callStatus.code = UniffiCallbackResponseStatus.ERROR;");
                                cb.AppendLine($"syncRet.callStatus.error_buf = {Converter(m.Throws)}.Lower(ex);");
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
                cb.AppendLine($"CompleteAsyncCallback_{slot.Id}(callbackTask, futureHandle, foreignHandle, uniffiFutureCallback, uniffiCallbackData);");
            }
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"private static async void CompleteAsyncCallback_{slot.Id}({taskRetType} callbackTask, UniffiForeignFutureHandle futureHandle, ulong foreignHandle, IntPtr uniffiFutureCallback, ulong uniffiCallbackData)"))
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
                            string loweredExpr = Lower(m.ReturnType, "result");
                            cb.AppendLine($"ret.returnValue = {loweredExpr};");
                        }
                        cb.AppendLine("ret.callStatus.code = UniffiCallbackResponseStatus.SUCCESS;");
                    }
                    if (m.Throws != null)
                    {
                        using (cb.Block($"catch ({ManagedType(m.Throws)} ex)"))
                        {
                            using (cb.Block("try"))
                            {
                                cb.AppendLine("ret.callStatus.code = UniffiCallbackResponseStatus.ERROR;");
                                cb.AppendLine($"ret.callStatus.error_buf = {Converter(m.Throws)}.Lower(ex);");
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
    }
}
