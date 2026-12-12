using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private readonly partial struct ManagedCalls
    {
        // All synchronous function and method results are lifted only after the
        // native call accepts its arguments, including when it returns a failure.
        internal void EmitSyncCall(CSharpCodeBuilder cb, string entryPoint,
            IReadOnlyList<FnParamMetadata> inputs, UniFFIType? result, string errorHandler, string? receiver = null)
        {
            cb.AppendLine("var status = new UniffiRustCallStatus();");
            if (result != null) cb.AppendLine($"{TypeHelper.ToFfiType(result)} res;");
            Invoke(cb, entryPoint, inputs, result == null ? null : "res", isAsync: false, receiver: receiver);
            EmitResult(cb, result, errorHandler);
        }

        internal void Invoke(CSharpCodeBuilder cb, string entryPoint, IReadOnlyList<FnParamMetadata> inputs,
            string? target, bool isAsync, string? receiver = null)
        {
            bool hasEmbeddedHandles = false;
            var lowered = new List<(string Type, string Name, string Lower, string Release)>();
            var callArgs = new List<string>();
            if (receiver != null) callArgs.Add("selfPtr");
            foreach (var input in inputs)
            {
                string name = TypeHelper.ToCamelCase(input.Name);
                if (TypeHelper.IsFfiPrimitive(input.Type))
                {
                    callArgs.Add(name);
                    continue;
                }

                var plan = new Lowering(input.Type, crate, resolve);
                string local = $"{TypeHelper.SanitizeIdentifier(name)}_lowered";
                string? release = plan.Release(local, requireCustomFree: receiver != null);
                if (release == null)
                {
                    callArgs.Add(plan.Lower(name));
                    continue;
                }
                hasEmbeddedHandles |= plan.TracksHandles;
                lowered.Add((plan.NativeType, local, plan.Lower(name), release));
                callArgs.Add(local);
            }
            if (!isAsync) callArgs.Add("ref status");

            string assignment = target == null ? "" : $"{target} = ";
            string call = $"{assignment}_UniFFILib.{entryPoint}({string.Join(", ", callArgs)});";
            if (lowered.Count == 0 && receiver == null)
            {
                cb.AppendLine(call);
                return;
            }

            if (hasEmbeddedHandles) cb.AppendLine("var __pendingHandles = new LoweredHandles();");
            foreach (var value in lowered) cb.AppendLine($"{value.Type} {value.Name} = default;");
            if (receiver != null) cb.AppendLine("IntPtr selfPtr = default;");
            using (cb.Block("try"))
            {
                foreach (var value in lowered) cb.AppendLine($"{value.Name} = {value.Lower};");
                if (receiver != null) cb.AppendLine("selfPtr = CloneRustArcPtr();");
                cb.AppendLine(call);
            }
            // A normal return (including an FFI error status) transfers ownership to Rust.
            using (cb.Block("catch"))
            {
                var releases = new List<string>();
                if (receiver != null)
                    releases.Add($"if (selfPtr != IntPtr.Zero) FfiConverterType{receiver}.ReleasePointer(selfPtr);");
                for (int i = lowered.Count - 1; i >= 0; i--) releases.Add(lowered[i].Release);
                if (hasEmbeddedHandles) releases.Add("__pendingHandles.Release();");
                EmitReleases(cb, releases);
                cb.AppendLine("throw;");
            }
        }
    }
}
