using System;
using System.Collections.Generic;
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
                AppendDocComment(cb, m.Docstring);
                foreach (var p in m.Inputs)
                {
                    AppendParamComment(cb, TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name)), p.Docstring);
                }
                string retType = m.ReturnType != null ? TypeHelper.ToCSharpType(m.ReturnType, crateNorm, namespaceResolver) : "void";
                if (m.IsAsync)
                {
                    retType = m.ReturnType != null ? $"Task<{retType}>" : "Task";
                }
                var paramDecls = new List<string>();
                foreach (var p in m.Inputs)
                {
                    string def = p.DefaultValue != null ? $" = {p.DefaultValue}" : "";
                    paramDecls.Add($"{TypeHelper.ToCSharpType(p.Type, crateNorm, namespaceResolver)} {TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name))}{def}");
                }
                string methodName = BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(m.Name), m.IsAsync);
                if (m.IsAsync)
                {
                    paramDecls.Add("CancellationToken cancellationToken = default");
                }
                cb.AppendLine($"{retType} {methodName}({string.Join(", ", paramDecls)});");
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
                cb.AppendLine($"FfiConverterType{objName}.ReleasePointer(_pointer);");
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
                AppendDocComment(cb, ctor.Docstring);
                foreach (var p in ctor.Inputs)
                {
                    AppendParamComment(cb, TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name)), p.Docstring);
                }

                var paramDecls = new List<string>();
                var callArgs = new List<string>();
                foreach (var p in ctor.Inputs)
                {
                    string def = p.DefaultValue != null ? $" = {p.DefaultValue}" : "";
                    paramDecls.Add($"{TypeHelper.ToCSharpType(p.Type, crateNorm, namespaceResolver)} {TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name))}{def}");
                    if (TypeHelper.IsFfiPrimitive(p.Type))
                    {
                        callArgs.Add(TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name)));
                    }
                    else
                    {
                        callArgs.Add($"{TypeHelper.ConverterInstance(p.Type, crateNorm, namespaceResolver)}.Lower({TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name))})");
                    }
                }

                string constructor = symbols.Constructor(obj.Name, ctor.Name);
                string ctorName = ctor.Name == "new" ? objName : TypeHelper.ToPascalCase(ctor.Name);
                string errorHandler = ctor.Throws != null ? TypeHelper.ConverterInstance(ctor.Throws, crateNorm, namespaceResolver) : "NullCallStatusErrorHandler.INSTANCE";

                if (ctor.IsAsync)
                {
                    string asyncCtorName = ctor.Name == "new" ? $"{objName}Async" : BindingNames.WithAsyncSuffix(ctorName);
                    var asyncParamDecls = new List<string>(paramDecls) { "CancellationToken cancellationToken = default" };
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public static Task<{objName}> {asyncCtorName}({string.Join(", ", asyncParamDecls)})"))
                    {
                        cb.AppendLine($"ulong futureHandle = _UniFFILib.{constructor}({string.Join(", ", callArgs)});");
                        EmitFutureCall(cb, UniFFIType.Primitive(TypeKind.Interface), crateNorm, namespaceResolver,
                            errorHandler, constructor: true);
                    }
                }
                else if (ctor.Name == "new")
                {
                    callArgs.Add("ref status");
                    cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public {objName}({string.Join(", ", paramDecls)})"))
                    {
                        cb.AppendLine("var status = new UniffiRustCallStatus();");
                        cb.AppendLine($"_pointer = _UniFFILib.{constructor}({string.Join(", ", callArgs)});");
                        cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
                    }
                }
                else
                {
                    callArgs.Add("ref status");
                    cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public static {objName} {ctorName}({string.Join(", ", paramDecls)})"))
                    {
                        cb.AppendLine("var status = new UniffiRustCallStatus();");
                        cb.AppendLine($"var ptr = _UniFFILib.{constructor}({string.Join(", ", callArgs)});");
                        cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
                        cb.AppendLine($"return CreateInternal(ptr);");
                    }
                }
                cb.AppendLine();
            }

            // Methods
            foreach (var m in obj.Methods)
            {
                AppendDocComment(cb, m.Docstring);
                foreach (var p in m.Inputs)
                {
                    AppendParamComment(cb, TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name)), p.Docstring);
                }

                string rawRetType = m.ReturnType != null ? TypeHelper.ToCSharpType(m.ReturnType, crateNorm, namespaceResolver) : "void";
                string retType = m.IsAsync ? (m.ReturnType != null ? $"Task<{rawRetType}>" : "Task") : rawRetType;
                var paramDecls = new List<string>();
                bool hasEmbeddedHandles = false;
                var lowered = new List<(string Type, string Name, string Lower, string? Release)>();
                var callArgs = new List<string>();
                foreach (var p in m.Inputs)
                {
                    string def = p.DefaultValue != null ? $" = {p.DefaultValue}" : "";
                    string pEscaped = TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name));
                    paramDecls.Add($"{TypeHelper.ToCSharpType(p.Type, crateNorm, namespaceResolver)} {pEscaped}{def}");
                    if (TypeHelper.IsFfiPrimitive(p.Type))
                    {
                        callArgs.Add(pEscaped);
                    }
                    else
                    {
                        string loweredVar = $"{TypeHelper.SanitizeIdentifier(TypeHelper.ToCamelCase(p.Name))}_lowered";
                        string converter = TypeHelper.ConverterClassName(p.Type, crateNorm, namespaceResolver);
                        string ffiType = TypeHelper.ToFfiType(p.Type);
                        string? release = p.Type.Kind switch
                        {
                            TypeKind.Interface => $"{converter}.ReleasePointer({loweredVar});",
                            TypeKind.CallbackInterface => $"{converter}.handleMap.Remove({loweredVar});",
                            TypeKind.String => $"_UniFFILib.Free({loweredVar});",
                            _ when ffiType == "RustBuffer" => $"{converter}.INSTANCE.Free({loweredVar});",
                            _ => null
                        };
                        bool canContainHandles = p.Type.Kind is TypeKind.Record or TypeKind.Enum or TypeKind.Sequence or TypeKind.Map or TypeKind.Set or TypeKind.Option;
                        hasEmbeddedHandles |= canContainHandles;
                        string tracking = canContainHandles ? ", ref __pendingHandles" : "";
                        lowered.Add((ffiType, loweredVar, $"{converter}.INSTANCE.Lower({pEscaped}{tracking})", release));
                        callArgs.Add(loweredVar);
                    }
                }

                string entryPoint = symbols.Method(obj.Name, m.Name);
                string methodName = BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(m.Name), m.IsAsync);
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
                string errorHandler = m.Throws != null ? TypeHelper.ConverterInstance(m.Throws, crateNorm, namespaceResolver) : "NullCallStatusErrorHandler.INSTANCE";
                string argsPrefix = callArgs.Count > 0 ? ", " + string.Join(", ", callArgs) : "";
                bool isStreamNext = streamDesc != null && ReferenceEquals(streamDesc.NextMethod, m);

                void EmitObjectCall(string assignment, string statusArgument)
                {
                    string call = $"{assignment}_UniFFILib.{entryPoint}(selfPtr{argsPrefix}{statusArgument});";
                    if (lowered.Count == 0)
                    {
                        cb.AppendLine("var selfPtr = CloneRustArcPtr();");
                        cb.AppendLine(call);
                        return;
                    }

                    if (hasEmbeddedHandles) cb.AppendLine("var __pendingHandles = new LoweredHandles();");
                    foreach (var value in lowered) cb.AppendLine($"{value.Type} {value.Name} = default;");
                    cb.AppendLine("IntPtr selfPtr = default;");
                    using (cb.Block("try"))
                    {
                        foreach (var value in lowered) cb.AppendLine($"{value.Name} = {value.Lower};");
                        cb.AppendLine("selfPtr = CloneRustArcPtr();");
                        cb.AppendLine(call);
                    }
                    // A normal return (including an FFI error status) transfers ownership to Rust.
                    using (cb.Block("catch"))
                    {
                        var releases = new List<string> { $"if (selfPtr != IntPtr.Zero) FfiConverterType{objName}.ReleasePointer(selfPtr);" };
                        for (int i = lowered.Count - 1; i >= 0; i--)
                        {
                            var value = lowered[i];
                            if (value.Release == null) continue;
                            string resource = value.Type == "RustBuffer" ? value.Name + ".data" : value.Name;
                            releases.Add($"if ({resource} != 0) {value.Release}");
                        }
                        if (hasEmbeddedHandles) releases.Add("__pendingHandles.Release();");
                        EmitReleases(0);
                        cb.AppendLine("throw;");

                        void EmitReleases(int index)
                        {
                            if (index == releases.Count - 1)
                            {
                                cb.AppendLine(releases[index]);
                                return;
                            }
                            using (cb.Block("try")) cb.AppendLine(releases[index]);
                            using (cb.Block("finally")) EmitReleases(index + 1);
                        }
                    }
                }

                if (m.IsAsync)
                {
                    var asyncParamDecls = new List<string>(paramDecls) { "CancellationToken cancellationToken = default" };
                    string signature = $"public {partialMod}{retType} {methodName}({string.Join(", ", asyncParamDecls)})";
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block(isStreamNext
                        ? $"private ValueTask<{rawRetType}> {methodName}ValueTask(CancellationToken cancellationToken = default)"
                        : signature))
                    {
                        cb.AppendLine("IncrementCallCounter();");
                        cb.AppendLine("ulong futureHandle;");
                        using (cb.Block("try"))
                        {
                            EmitObjectCall("futureHandle = ", "");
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
                    using (cb.Block($"public {partialMod}{retType} {methodName}({string.Join(", ", paramDecls)})"))
                    {

                        cb.AppendLine("IncrementCallCounter();");
                        using (cb.Block("try"))
                        {
                            cb.AppendLine("var status = new UniffiRustCallStatus();");
                            if (m.ReturnType == null)
                            {
                                EmitObjectCall("", ", ref status");
                                cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
                            }
                            else
                            {
                                cb.AppendLine($"{TypeHelper.ToFfiType(m.ReturnType)} res;");
                                EmitObjectCall("res = ", ", ref status");
                                cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
                                if (TypeHelper.IsFfiPrimitive(m.ReturnType))
                                {
                                    cb.AppendLine("return res;");
                                }
                                else
                                {
                                    cb.AppendLine($"return {TypeHelper.ConverterInstance(m.ReturnType, crateNorm, namespaceResolver)}.Lift(res);");
                                }
                            }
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
