using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private sealed partial class CallbackEmitter
    {
        internal void EmitAsync(CallbackSlot slot)
        {
            var method = slot.Method;
            string task = method.ReturnType != null ? $"Task<{ManagedType(method.ReturnType)}>" : "Task";

            using (slot.BeginImplementation(cb))
            {
                using (cb.Block($"if (!FfiConverterType{callback}.handleMap.TryGet(uniffiHandle, out var obj) || obj == null)"))
                {
                    DropCallback("pEarlyDropped");
                    cb.AppendLine($"var earlyRet = new {slot.ResultStruct}();");
                    UnexpectedError("earlyRet.callStatus.", "$\"No callback found for handle {uniffiHandle}\"");
                    Reply(slot, "earlyRet");
                    cb.AppendLine("return;");
                }
                cb.AppendLine();

                // Dispatch can fail before the implementation returns a Task.
                cb.AppendLine($"{task} callbackTask;");
                using (cb.Block("try"))
                    Dispatch(method, Arguments(method), "callbackTask = ");
                if (method.Throws != null)
                {
                    using (cb.Block($"catch ({ManagedType(method.Throws)} syncEx)"))
                    {
                        DropCallback("pSyncErrDrop");
                        cb.AppendLine($"var syncErrRet = new {slot.ResultStruct}();");
                        DeclaredError("syncErrRet.callStatus.", method.Throws, "syncEx");
                        Reply(slot, "syncErrRet");
                        cb.AppendLine("return;");
                    }
                }
                using (cb.Block("catch (Exception syncEx)"))
                {
                    DropCallback("pSyncExDrop");
                    cb.AppendLine($"var syncExRet = new {slot.ResultStruct}();");
                    UnexpectedError("syncExRet.callStatus.", "syncEx.Message");
                    Reply(slot, "syncExRet");
                    cb.AppendLine("return;");
                }
                cb.AppendLine();

                // Already-completed tasks do not need a foreign future handle.
                using (cb.Block("if (callbackTask.IsCompleted)"))
                {
                    DropCallback("pSyncDrop");
                    TaskResult(slot, deferred: false);
                    cb.AppendLine("return;");
                }
                cb.AppendLine();

                cb.AppendLine("var futureHandle = new UniffiForeignFutureHandle();");
                cb.AppendLine("var foreignHandle = _UniFFIAsync.ForeignFuturesMap.Insert(futureHandle);");
                using (cb.Block("unsafe")) DropCallback("pDropped", "foreignHandle");
                cb.AppendLine($"CompleteAsyncCallback_{slot.Id}(callbackTask, futureHandle, foreignHandle, uniffiFutureCallback, uniffiCallbackData);");
            }
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block($"private static async void CompleteAsyncCallback_{slot.Id}({task} callbackTask, " +
                "UniffiForeignFutureHandle futureHandle, ulong foreignHandle, IntPtr uniffiFutureCallback, ulong uniffiCallbackData)"))
            {
                using (cb.Block("try"))
                {
                    TaskResult(slot, deferred: true);
                }
                using (cb.Block("catch")) { }
                using (cb.Block("finally"))
                {
                    cb.AppendLine("_UniFFIAsync.ForeignFuturesMap.Remove(foreignHandle, out _);");
                    cb.AppendLine("futureHandle.Dispose();");
                }
            }
            cb.AppendLine();
        }

        private void DropCallback(string pointer, string handle = "0")
        {
            cb.AppendLine($"var {pointer} = (ForeignFutureDroppedCallbackStruct*)uniffiOutReturn.ToPointer();");
            cb.AppendLine($"{pointer}->handle = {handle};");
            cb.AppendLine($"{pointer}->free = _UniFFIAsync.DroppedCallbackPointer;");
        }

        private void Reply(CallbackSlot slot, string result) =>
            cb.AppendLine($"((delegate* unmanaged[Cdecl]<ulong, {slot.ResultStruct}, void>)uniffiFutureCallback)(uniffiCallbackData, {result});");

        private void TaskResult(CallbackSlot slot, bool deferred)
        {
            var method = slot.Method;
            string result = deferred ? "ret" : "syncRet";
            string status = $"{result}.callStatus.";
            Lowering? output = deferred && method.ReturnType is { } type && !TypeHelper.IsFfiPrimitive(type)
                ? new Lowering(type, crate, resolve) : null;
            Lowering? error = deferred && method.Throws != null ? new Lowering(method.Throws, crate, resolve) : null;
            bool track = output?.TracksHandles == true || error?.TracksHandles == true;

            cb.AppendLine($"var {result} = new {slot.ResultStruct}();");
            if (track) cb.AppendLine("var __pendingHandles = new LoweredHandles();");
            using (cb.Block("try"))
            {
                string read = deferred ? "await callbackTask.ConfigureAwait(false)" : "callbackTask.GetAwaiter().GetResult()";
                if (method.ReturnType == null) cb.AppendLine($"{read};");
                else
                {
                    cb.AppendLine($"var result = {read};");
                    if (output is { } plan)
                    {
                        cb.AppendLine("if (futureHandle.IsDropped) return;");
                        LowerReply(plan, $"{result}.returnValue", "result");
                    }
                    else cb.AppendLine($"{result}.returnValue = {Lower(method.ReturnType, "result")};");
                }
                cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.SUCCESS;");
            }
            if (method.Throws != null)
            {
                using (cb.Block($"catch ({ManagedType(method.Throws)} ex)"))
                {
                    if (deferred) cb.AppendLine("if (futureHandle.IsDropped) return;");
                    DeclaredError(status, method.Throws, "ex", error);
                }
            }
            using (cb.Block("catch (Exception ex)"))
            {
                if (deferred) cb.AppendLine("if (futureHandle.IsDropped) return;");
                UnexpectedError(status, "ex.Message");
            }

            if (!deferred)
            {
                Reply(slot, result);
                return;
            }

            // A drop can arrive inside Lower, after the early checks. Rust owns
            // the buffer and its handles only if this continuation wins the claim.
            using (cb.Block("if (futureHandle.TryClaimCallback())"))
            {
                using (cb.Block("unsafe")) Reply(slot, result);
            }
            using (cb.Block("else"))
            {
                if (track)
                {
                    using (cb.Block("try")) ReleaseReply(output, error);
                    using (cb.Block("finally")) cb.AppendLine("__pendingHandles.Release();");
                }
                else ReleaseReply(output, error);
            }
        }

        private void LowerReply(Lowering plan, string target, string value)
        {
            string assign = $"{target} = {plan.Lower(value)};";
            if (!plan.TracksHandles)
            {
                cb.AppendLine(assign);
                return;
            }

            // A failed composite write frees the buffer inside the converter.
            // Roll back its partial handles before constructing an error reply.
            using (cb.Block("try")) cb.AppendLine(assign);
            using (cb.Block("catch"))
            {
                cb.AppendLine("__pendingHandles.Release();");
                cb.AppendLine("throw;");
            }
        }

        private void ReleaseReply(Lowering? output, Lowering? error)
        {
            if (output?.Release("ret.returnValue") is { } value) cb.AppendLine(value);
            if (error?.Release("ret.callStatus.error_buf") is { } declared)
            {
                using (cb.Block("if (ret.callStatus.IsError())")) cb.AppendLine(declared);
                cb.AppendLine("else if (ret.callStatus.error_buf.data != 0) _UniFFILib.Free(ret.callStatus.error_buf);");
            }
            else cb.AppendLine("if (ret.callStatus.error_buf.data != 0) _UniFFILib.Free(ret.callStatus.error_buf);");
        }

        private void DeclaredError(string status, UniFFIType type, string exception, Lowering? error = null)
        {
            using (cb.Block("try"))
            {
                cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.ERROR;");
                if (error is { } plan) LowerReply(plan, status + "error_buf", exception);
                else cb.AppendLine($"{status}error_buf = {Converter(type)}.Lower({exception});");
            }
            using (cb.Block("catch"))
                cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
        }

        private void UnexpectedError(string status, string message)
        {
            cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
            using (cb.Block("try"))
                cb.AppendLine($"{status}error_buf = FfiConverterString.INSTANCE.Lower({message});");
            using (cb.Block("catch")) { }
        }
    }
}
