using System;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateObject(CSharpCodeBuilder cb, ObjectMetadata obj, string crateNorm, ComponentInterface ci, Func<string, string>? namespaceResolver = null, CodeGeneratorOptions? options = null)
    {
        options ??= new CodeGeneratorOptions();
        string objName = TypeHelper.ToPascalCase(obj.Name);
        string ifaceName = "I" + objName;
        var symbols = new NativeSymbols(crateNorm);
        var calls = new ManagedCalls(crateNorm, namespaceResolver);

        var streamDesc = AsyncStreamHeuristic.Detect(obj, ci, options.EffectiveUseNativeUnions);

        // Interface
        AppendDocComment(cb, obj.Docstring);
        string ifaceInheritance = streamDesc != null
            ? $": IDisposable, IAsyncEnumerable<{streamDesc.CSharpItemType}>"
            : ": IDisposable";
        using (cb.Block($"public partial interface {ifaceName} {ifaceInheritance}"))
        {
            foreach (var m in obj.Methods)
            {
                AppendCallDocs(cb, m.Docstring, m.Inputs);
                var signature = calls.Signature(m.Name, m.Inputs, m.ReturnType, m.IsAsync);
                cb.AppendLine($"{signature.Declaration};");
            }
        }
        cb.AppendLine();

        // Class
        AppendDocComment(cb, obj.Docstring);
        using (cb.Block($"public partial class {objName} : {ifaceName}"))
        {
            // Bit 0: destroyed flag (1), Bit 1: freed flag (2), Bits 2+: active/owner refcount step (4)
            cb.AppendLine("protected IntPtr _pointer;");
            cb.AppendLine("private long _state = 4L;");
            cb.AppendLine();
            cb.AppendLine($"internal {objName}(IntPtr pointer, bool isInternal)");
            using (cb.Block(""))
            {
                cb.AppendLine("_pointer = pointer;");
                cb.AppendLine("_state = 4L;");
            }
            cb.AppendLine($"internal static {objName} CreateInternal(IntPtr pointer) => new {objName}(pointer, true);");
            cb.AppendLine("internal IntPtr Pointer => _pointer;");
            cb.AppendLine();

            cb.AppendLine("[System.Diagnostics.CodeAnalysis.DoesNotReturn]");
            cb.AppendLine("[MethodImpl(MethodImplOptions.NoInlining)]");
            using (cb.Block("private static void ThrowDisposed()"))
            {
                cb.AppendLine($"throw new ObjectDisposedException(nameof({objName}));");
            }
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block("protected void FreeRustArcPtr()"))
            {
                // The finalizer also runs when a constructor fails before acquiring its Arc.
                cb.AppendLine($"if (_pointer != IntPtr.Zero) FfiConverterType{objName}.ReleasePointer(_pointer);");
            }
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
            using (cb.Block("protected IntPtr CloneRustArcPtr()"))
            {
                cb.AppendLine("if (_pointer == IntPtr.Zero) ThrowDisposed();");
                cb.AppendLine("var status = new UniffiRustCallStatus();");
                cb.AppendLine($"var res = _UniFFILib.{symbols.Clone(obj.Name)}(_pointer, ref status);");
                cb.AppendLine("if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, NullCallStatusErrorHandler.INSTANCE, _UniFFILib.Free);");
                cb.AppendLine("return res;");
            }
            cb.AppendLine();

            using (cb.Block("public void Destroy()"))
            {
                using (cb.Block("while (true)"))
                {
                    cb.AppendLine("long cur = Volatile.Read(ref _state);");
                    cb.AppendLine("if ((cur & 1L) != 0) return;");
                    cb.AppendLine("long next = (cur == 4L) ? 3L : ((cur - 4L) | 1L);");
                    using (cb.Block("if (Interlocked.CompareExchange(ref _state, next, cur) == cur)"))
                    {
                        cb.AppendLine("if (next == 3L) FreeRustArcPtr();");
                        cb.AppendLine("return;");
                    }
                }
            }
            cb.AppendLine();

            using (cb.Block("public void Dispose()"))
            {
                cb.AppendLine("Destroy();");
                cb.AppendLine("GC.SuppressFinalize(this);");
            }
            cb.AppendLine();

            cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
            using (cb.Block("private void IncrementCallCounter()"))
            {
                cb.AppendLine("long state = Interlocked.Add(ref _state, 4L);");
                using (cb.Block("if ((state & 1L) != 0)"))
                {
                    cb.AppendLine("DecrementCallCounter();");
                    cb.AppendLine("ThrowDisposed();");
                }
            }
            cb.AppendLine();

            cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
            using (cb.Block("private void DecrementCallCounter()"))
            {
                cb.AppendLine("long state = Interlocked.Add(ref _state, -4L);");
                using (cb.Block("if (state == 1L && (Interlocked.Or(ref _state, 2L) & 2L) == 0L)"))
                {
                    cb.AppendLine("FreeRustArcPtr();");
                }
            }
            cb.AppendLine();

            using (cb.Block("internal void CallWithPointer(Action<IntPtr> action)"))
            {
                cb.AppendLine("IncrementCallCounter();");
                using (cb.Block("try"))
                {
                    cb.AppendLine("action(CloneRustArcPtr());");
                }
                using (cb.Block("finally"))
                {
                    cb.AppendLine("DecrementCallCounter();");
                }
            }
            cb.AppendLine();

            using (cb.Block("internal T CallWithPointer<T>(Func<IntPtr, T> func)"))
            {
                cb.AppendLine("IncrementCallCounter();");
                using (cb.Block("try"))
                {
                    cb.AppendLine("return func(CloneRustArcPtr());");
                }
                using (cb.Block("finally"))
                {
                    cb.AppendLine("DecrementCallCounter();");
                }
            }
            cb.AppendLine();

            using (cb.Block("internal IntPtr ClonePointer()"))
            {
                cb.AppendLine("IncrementCallCounter();");
                using (cb.Block("try"))
                {
                    cb.AppendLine("return CloneRustArcPtr();");
                }
                using (cb.Block("finally"))
                {
                    cb.AppendLine("DecrementCallCounter();");
                }
            }
            cb.AppendLine();

            // Constructors
            foreach (var ctor in obj.Constructors)
            {
                AppendCallDocs(cb, ctor.Docstring, ctor.Inputs);
                string parameters = calls.Parameters(ctor.Inputs, cancellation: ctor.IsAsync);
                string arguments = calls.Arguments(ctor.Inputs, ctor.IsAsync);
                string constructor = symbols.Constructor(obj.Name, ctor.Name);
                bool primary = ctor.Name == "new";
                string ctorName = primary ? objName : TypeHelper.ToPascalCase(ctor.Name);
                string errorHandler = calls.ErrorHandler(ctor.Throws);
                if (ctor.IsAsync)
                {
                    string asyncCtorName = primary ? $"{objName}Async" : BindingNames.WithAsyncSuffix(ctorName);
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public static Task<{objName}> {asyncCtorName}({parameters})"))
                    {
                        cb.AppendLine($"ulong futureHandle = _UniFFILib.{constructor}({arguments});");
                        EmitFutureCall(cb, UniFFIType.Primitive(TypeKind.Interface), crateNorm, namespaceResolver,
                            errorHandler, constructor: true);
                    }
                }
                else
                {
                    cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                    cb.AppendLine("[SkipLocalsInit]");
                    string declaration = primary ? objName : $"static {objName} {ctorName}";
                    using (cb.Block($"public {declaration}({parameters})"))
                    {
                        cb.AppendLine("var status = new UniffiRustCallStatus();");
                        string target = primary ? "_pointer" : "var ptr";
                        cb.AppendLine($"{target} = _UniFFILib.{constructor}({arguments});");
                        calls.EmitResult(cb, null, errorHandler);
                        if (!primary) cb.AppendLine("return CreateInternal(ptr);");
                    }
                }
                cb.AppendLine();
            }

            // Methods
            foreach (var m in obj.Methods)
            {
                AppendCallDocs(cb, m.Docstring, m.Inputs);
                var (methodName, rawRetType, declaration) = calls.Signature(m.Name, m.Inputs, m.ReturnType, m.IsAsync);
                string entryPoint = symbols.Method(obj.Name, m.Name);
                bool isPartialMethod = false;
                if (options.MethodConfigs != null)
                {
                    if ((options.MethodConfigs.TryGetValue($"{objName}.{methodName}", out var mCfg) ||
                         options.MethodConfigs.TryGetValue($"{objName}.{TypeHelper.ToPascalCase(m.Name)}", out mCfg) ||
                         options.MethodConfigs.TryGetValue(methodName, out mCfg) ||
                         options.MethodConfigs.TryGetValue(m.Name, out mCfg)) && mCfg.IsPartial)
                    {
                        isPartialMethod = true;
                    }
                }
                string partialMod = isPartialMethod ? "partial " : "";
                string errorHandler = calls.ErrorHandler(m.Throws);
                bool isStreamNext = streamDesc != null && ReferenceEquals(streamDesc.NextMethod, m);

                if (m.IsAsync)
                {
                    string signature = $"public {partialMod}{declaration}";
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block(isStreamNext
                        ? $"private ValueTask<{rawRetType}> {methodName}ValueTask(CancellationToken cancellationToken = default)"
                        : signature))
                    {
                        cb.AppendLine("IncrementCallCounter();");
                        cb.AppendLine("ulong futureHandle;");
                        using (cb.Block("try"))
                        {
                            calls.EmitObjectCall(cb, objName, entryPoint, m);
                        }
                        using (cb.Block("finally"))
                        {
                            cb.AppendLine("DecrementCallCounter();");
                        }
                        EmitFutureCall(cb, m.ReturnType, crateNorm, namespaceResolver, errorHandler, valueTask: isStreamNext);
                    }
                    if (isStreamNext)
                    {
                        cb.AppendLine();
                        cb.AppendLine($"{signature} => {methodName}ValueTask(cancellationToken).AsTask();");
                    }
                }
                else
                {
                    cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public {partialMod}{declaration}"))
                    {

                        cb.AppendLine("IncrementCallCounter();");
                        using (cb.Block("try"))
                        {
                            cb.AppendLine("var status = new UniffiRustCallStatus();");
                            if (m.ReturnType != null) cb.AppendLine($"{TypeHelper.ToFfiType(m.ReturnType)} res;");
                            calls.EmitObjectCall(cb, objName, entryPoint, m);
                            calls.EmitResult(cb, m.ReturnType, errorHandler);
                        }
                        using (cb.Block("finally"))
                        {
                            cb.AppendLine("DecrementCallCounter();");
                        }
                    }
                }
                cb.AppendLine();
            }

            if (streamDesc != null)
            {
                string nextMethodName = BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(streamDesc.NextMethod.Name), streamDesc.NextMethod.IsAsync);

                cb.AppendLine("/// <summary>");
                cb.AppendLine($"/// Returns an async enumerator that iterates through the {streamDesc.CSharpItemType} stream.");
                cb.AppendLine("/// </summary>");
                cb.AppendLine("/// <param name=\"cancellationToken\">A token that may be used to cancel the read operation.</param>");
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public async IAsyncEnumerator<{streamDesc.CSharpItemType}> GetAsyncEnumerator(CancellationToken cancellationToken = default)"))
                {
                    using (cb.Block("while (!cancellationToken.IsCancellationRequested)"))
                    {
                        cb.AppendLine($"var item = await {nextMethodName}ValueTask(cancellationToken).ConfigureAwait(false);");
                        if (streamDesc.IsValueType)
                        {
                            using (cb.Block("if (!item.HasValue)"))
                            {
                                cb.AppendLine("yield break;");
                            }
                            cb.AppendLine("yield return item.Value;");
                        }
                        else
                        {
                            using (cb.Block("if (item is null)"))
                            {
                                cb.AppendLine("yield break;");
                            }
                            cb.AppendLine("yield return item;");
                        }
                    }
                    cb.AppendLine();
                    cb.AppendLine("cancellationToken.ThrowIfCancellationRequested();");
                }
                cb.AppendLine();
            }

            // Finalizer & IDisposable
            cb.AppendLine($"~{objName}() => Destroy();");
        }
        cb.AppendLine();

        // Object Converter
        using (cb.Block($"public sealed partial class FfiConverterType{objName} : FfiConverter<{objName}, IntPtr>"))
        {
            cb.AppendLine($"public static readonly FfiConverterType{objName} INSTANCE = new();");
            cb.AppendLine();
            using (cb.Block("public static void ReleasePointer(IntPtr pointer)"))
            {
                cb.AppendLine("var status = new UniffiRustCallStatus();");
                cb.AppendLine($"_UniFFILib.{symbols.Free(obj.Name)}(pointer, ref status);");
                cb.AppendLine("if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, NullCallStatusErrorHandler.INSTANCE, _UniFFILib.Free);");
            }
            cb.AppendLine($"public override IntPtr Lower({objName} value) => value != null ? value.ClonePointer() : IntPtr.Zero;");
            cb.AppendLine($"public override {objName} Lift(IntPtr value) => {objName}.CreateInternal(value);");
            cb.AppendLine($"public override int AllocationSize({objName} value) => 8;");
            cb.AppendLine($"public override void Write({objName} value, ref BigEndianStream stream) => stream.WriteOwnedHandle(unchecked((ulong)Lower(value).ToInt64()), static h => ReleasePointer((IntPtr)unchecked((long)h)));");
            cb.AppendLine($"public override {objName} Read(ref BigEndianStream stream) => Lift((IntPtr)stream.ReadInt64());");
        }
        cb.AppendLine();
    }
}
