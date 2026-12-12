using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private sealed partial class CallbackEmitter(CSharpCodeBuilder cb, string callback, string crate,
        Func<string, string>? resolve, CallbackDispatch.Target[] implementations)
    {
        private string ManagedType(UniFFIType type) => TypeHelper.ToCSharpType(type, crate, resolve);
        private string Converter(UniFFIType type) => TypeHelper.ConverterInstance(type, crate, resolve);

        private string Lower(UniFFIType type, string value) => TypeHelper.IsFfiPrimitive(type)
            ? value : $"{Converter(type)}.Lower({value})";

        private List<string> Arguments(TraitMethodMetadata method)
        {
            var arguments = new List<string>();
            foreach (var input in method.Inputs)
            {
                string argument = CallbackDispatch.Argument(arguments.Count);
                if (!TypeHelper.IsFfiPrimitive(input.Type))
                {
                    string lift = $"{Converter(input.Type)}.Lift({argument})";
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

        private void Dispatch(TraitMethodMetadata method, List<string> arguments, string assignment)
        {
            string name = BindingNames.UniFfiMethod(method.Name, method.IsAsync);
            string args = string.Join(", ", arguments);
            string Invoke(string target) => $"{assignment}{target}.{name}({args});";

            for (int i = 0; i < implementations.Length; i++)
            {
                string keyword = i == 0 ? "if" : "else if";
                string condition = $"{keyword} ({implementations[i].Condition("obj")})";
                string invoke = Invoke(implementations[i].Local);
                if (method.IsAsync)
                {
                    cb.AppendLine(condition);
                    using (cb.Block("")) cb.AppendLine(invoke);
                }
                else cb.AppendLine($"{condition} {invoke}");
            }

            string fallback = Invoke("obj");
            if (implementations.Length == 0) cb.AppendLine(fallback);
            else if (method.IsAsync)
            {
                using (cb.Block("else")) cb.AppendLine(fallback);
            }
            else cb.AppendLine($"else {fallback}");
        }

        internal void EmitSync(CallbackSlot slot)
        {
            var m = slot.Method;
            var names = ParameterNames.For(m.Inputs, static input => input.Name);
            var inputs = new List<string>();
            for (int i = 0; i < m.Inputs.Count; i++)
                inputs.Add($"{ManagedType(m.Inputs[i].Type)} {names[i]}");
            string hook = CallbackDispatch.HookParameters(BindingNames.CallbackInterface(callback),
                string.Join(", ", inputs), m.ReturnType == null ? null : ManagedType(m.ReturnType), names);
            cb.AppendLine($"static partial void TryDevirtualize_{slot.Id}({hook});");
            cb.AppendLine();

            using (slot.BeginImplementation(cb))
            {
                using (cb.Block($"if (!FfiConverterType{callback}.handleMap.TryGet(uniffiHandle, out var obj) || obj == null)"))
                {
                    UnexpectedError("callStatus->", "$\"No callback found for handle {uniffiHandle}\"");
                    cb.AppendLine("return;");
                }
                using (cb.Block("try"))
                {
                    var arguments = Arguments(m);
                    var hookArgs = new List<string> { "obj" };
                    hookArgs.AddRange(arguments);
                    cb.AppendLine("bool handled = false;");
                    if (m.ReturnType != null)
                    {
                        cb.AppendLine($"{ManagedType(m.ReturnType)} res = default!;");
                        hookArgs.Add("ref res");
                    }
                    hookArgs.Add("ref handled");
                    cb.AppendLine($"TryDevirtualize_{slot.Id}({string.Join(", ", hookArgs)});");
                    using (cb.Block("if (!handled)"))
                        Dispatch(m, arguments, m.ReturnType == null ? "" : "res = ");

                    if (m.ReturnType != null)
                    {
                        string ffiRet = TypeHelper.ToFfiType(m.ReturnType);
                        string loweredExpr = Lower(m.ReturnType, "res");
                        using (cb.Block("unsafe"))
                        {
                            cb.AppendLine($"*({ffiRet}*)uniffiOutReturn.ToPointer() = {loweredExpr};");
                        }
                    }
                    cb.AppendLine("callStatus->code = UniffiCallbackResponseStatus.SUCCESS;");
                }
                if (m.Throws != null)
                {
                    using (cb.Block($"catch ({ManagedType(m.Throws)} ex)"))
                        DeclaredError("callStatus->", m.Throws, "ex");
                }
                using (cb.Block("catch (Exception ex)"))
                    UnexpectedError("callStatus->", "ex.Message");
            }
            cb.AppendLine();
        }

        // Encoding an error (even reading Exception.Message) can itself fail.
        // Never propagate that second exception through an unmanaged callback.
        private void DeclaredError(string status, UniFFIType type, string exception, Lowering? error = null)
        {
            using (cb.Block("try"))
            {
                cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.ERROR;");
                if (error is { } plan) LowerReply(plan, status + "error_buf", exception);
                else cb.AppendLine($"{status}error_buf = {Converter(type)}.Lower({exception});");
            }
            using (cb.Block("catch"))
            {
                cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
                cb.AppendLine($"{status}error_buf = default;");
            }
        }

        private void UnexpectedError(string status, string message)
        {
            cb.AppendLine($"{status}code = UniffiCallbackResponseStatus.UNEXPECTED_ERROR;");
            using (cb.Block("try"))
                cb.AppendLine($"{status}error_buf = FfiConverterString.INSTANCE.Lower({message});");
            using (cb.Block("catch"))
                cb.AppendLine($"{status}error_buf = default;");
        }
    }
}
