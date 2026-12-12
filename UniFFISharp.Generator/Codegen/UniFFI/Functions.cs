using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateTopLevelMethods(CSharpCodeBuilder cb, ComponentInterface ci, string crateNorm, Func<string, string>? namespaceResolver = null, Dictionary<string, Arbitration.MethodEmissionConfig>? methodConfigs = null)
    {
        string className = BindingNames.MethodsClass(TypeHelper.ToPascalCase(crateNorm));

        var fnsToEmit = new List<(FnMetadata fn, bool isPartial)>();
        foreach (var fn in ci.Functions)
        {
            string pascal = TypeHelper.ToPascalCase(fn.Name);
            bool emit = true;
            bool isPartial = false;
            if (methodConfigs != null)
            {
                if (methodConfigs.TryGetValue(pascal, out var cfg) ||
                    methodConfigs.TryGetValue(fn.Name, out cfg))
                {
                    emit = cfg.EmitMethod;
                    isPartial = cfg.IsPartial;
                }
            }
            if (emit)
            {
                fnsToEmit.Add((fn, isPartial));
            }
        }

        if (fnsToEmit.Count == 0) return;

        using (cb.Block($"public static partial class {className}"))
        {
            foreach (var (fn, isPartial) in fnsToEmit)
            {
                AppendDocComment(cb, fn.Docstring);
                foreach (var p in fn.Inputs)
                {
                    AppendParamComment(cb, TypeHelper.EscapeIdentifier(TypeHelper.ToCamelCase(p.Name)), p.Docstring);
                }

                string rawRetType = fn.ReturnType != null ? TypeHelper.ToCSharpType(fn.ReturnType, crateNorm, namespaceResolver) : "void";
                string retType = fn.IsAsync ? (fn.ReturnType != null ? $"Task<{rawRetType}>" : "Task") : rawRetType;
                var paramDecls = new List<string>();
                var callArgs = new List<string>();

                foreach (var p in fn.Inputs)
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

                string entryPoint = new NativeSymbols(crateNorm).Function(fn.Name);
                string methodName = BindingNames.WithAsyncSuffix(TypeHelper.ToPascalCase(fn.Name), fn.IsAsync);
                string errorHandler = fn.Throws != null ? TypeHelper.ConverterInstance(fn.Throws, crateNorm, namespaceResolver) : "NullCallStatusErrorHandler.INSTANCE";
                string partialMod = isPartial ? "partial " : "";

                if (fn.IsAsync)
                {
                    var asyncParamDecls = new List<string>(paramDecls) { "CancellationToken cancellationToken = default" };
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public static {partialMod}{retType} {methodName}({string.Join(", ", asyncParamDecls)})"))
                    {
                        cb.AppendLine($"ulong futureHandle = _UniFFILib.{entryPoint}({string.Join(", ", callArgs)});");
                        EmitFutureCall(cb, fn.ReturnType, crateNorm, namespaceResolver, errorHandler);
                    }
                }
                else
                {
                    callArgs.Add("ref status");
                    cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                    cb.AppendLine("[SkipLocalsInit]");
                    using (cb.Block($"public static {partialMod}{retType} {methodName}({string.Join(", ", paramDecls)})"))
                    {
                        cb.AppendLine("var status = new UniffiRustCallStatus();");
                        if (fn.ReturnType == null)
                        {
                            cb.AppendLine($"_UniFFILib.{entryPoint}({string.Join(", ", callArgs)});");
                            cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
                        }
                        else
                        {
                            cb.AppendLine($"var res = _UniFFILib.{entryPoint}({string.Join(", ", callArgs)});");
                            cb.AppendLine($"if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, {errorHandler}, _UniFFILib.Free);");
                            if (TypeHelper.IsFfiPrimitive(fn.ReturnType))
                            {
                                cb.AppendLine("return res;");
                            }
                            else
                            {
                                cb.AppendLine($"return {TypeHelper.ConverterInstance(fn.ReturnType, crateNorm, namespaceResolver)}.Lift(res);");
                            }
                        }
                    }
                }
                cb.AppendLine();
            }
        }
    }
}
