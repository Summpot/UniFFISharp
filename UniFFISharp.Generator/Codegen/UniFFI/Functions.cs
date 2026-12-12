using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateTopLevelMethods(CSharpCodeBuilder cb, ComponentInterface ci, string crateNorm, Func<string, string>? namespaceResolver = null, Dictionary<string, Arbitration.MethodEmissionConfig>? methodConfigs = null)
    {
        string className = BindingNames.MethodsClass(TypeHelper.ToPascalCase(crateNorm));

        var calls = new ManagedCalls(crateNorm, namespaceResolver);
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
                AppendCallDocs(cb, fn.Docstring, fn.Inputs);
                var signature = calls.Signature(fn.Name, fn.Inputs, fn.ReturnType, fn.IsAsync);
                string arguments = calls.Arguments(fn.Inputs, fn.IsAsync);
                string entryPoint = new NativeSymbols(crateNorm).Function(fn.Name);
                string errorHandler = calls.ErrorHandler(fn.Throws);
                string partialMod = isPartial ? "partial " : "";

                if (!fn.IsAsync) cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public static {partialMod}{signature.Declaration}"))
                {
                    string call = $"_UniFFILib.{entryPoint}({arguments});";
                    if (fn.IsAsync)
                    {
                        cb.AppendLine($"ulong futureHandle = {call}");
                        EmitFutureCall(cb, fn.ReturnType, crateNorm, namespaceResolver, errorHandler);
                    }
                    else
                    {
                        cb.AppendLine("var status = new UniffiRustCallStatus();");
                        cb.AppendLine(fn.ReturnType == null ? call : $"var res = {call}");
                        calls.EmitResult(cb, fn.ReturnType, errorHandler);
                    }
                }
                cb.AppendLine();
            }
        }
    }
}
