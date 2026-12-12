using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private readonly partial struct ManagedCalls
    {
        internal void EmitObjectCall(CSharpCodeBuilder cb, string objName, string entryPoint, MethodMetadata method)
        {
            bool hasEmbeddedHandles = false;
            var lowered = new List<(string Type, string Name, string Lower, string? Release)>();
            var callArgs = new List<string>();
            foreach (var p in method.Inputs)
            {
                string pEscaped = TypeHelper.ToCamelCase(p.Name);
                if (TypeHelper.IsFfiPrimitive(p.Type))
                {
                    callArgs.Add(pEscaped);
                }
                else
                {
                    string loweredVar = $"{TypeHelper.SanitizeIdentifier(pEscaped)}_lowered";
                    var plan = new Lowering(p.Type, crate, resolve);
                    hasEmbeddedHandles |= plan.TracksHandles;
                    lowered.Add((plan.NativeType, loweredVar, plan.Lower(pEscaped), plan.Release(loweredVar)));
                    callArgs.Add(loweredVar);
                }
            }

            string assignment = method.IsAsync ? "futureHandle = " : method.ReturnType == null ? "" : "res = ";
            string statusArgument = method.IsAsync ? "" : ", ref status";
            string argsPrefix = callArgs.Count > 0 ? ", " + string.Join(", ", callArgs) : "";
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
                    if (value.Release != null) releases.Add(value.Release);
                }
                if (hasEmbeddedHandles) releases.Add("__pendingHandles.Release();");
                EmitReleases(cb, releases);
                cb.AppendLine("throw;");
            }
        }
    }
}
