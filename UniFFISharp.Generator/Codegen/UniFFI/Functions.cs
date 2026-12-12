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
                var call = new ManagedCall(crateNorm, namespaceResolver, fn.Inputs, fn.IsAsync);
                call.AppendDocs(cb, fn.Docstring);
                var signature = call.Signature(fn.Name, fn.ReturnType);
                string entryPoint = new NativeSymbols(crateNorm).Function(fn.Name);
                string errorHandler = call.ErrorHandler(fn.Throws);
                string partialMod = isPartial ? "partial " : "";

                if (!fn.IsAsync) cb.AppendLine("[MethodImpl(MethodImplOptions.AggressiveInlining)]");
                cb.AppendLine("[SkipLocalsInit]");
                using (cb.Block($"public static {partialMod}{signature.Declaration}"))
                {
                    if (fn.IsAsync) call.EmitFutureCall(cb, entryPoint, fn.ReturnType, errorHandler);
                    else call.EmitSyncCall(cb, entryPoint, fn.ReturnType, errorHandler);
                }
                cb.AppendLine();
            }
        }
    }
}
