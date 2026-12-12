using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private readonly partial struct ManagedCall
    {
        // Ownership passes to Rust when the call returns. Check its status
        // before lifting the result, outside the argument rollback scope.
        internal void EmitSyncCall(CSharpCodeBuilder cb, string entryPoint, UniFFIType? result,
            string errorHandler, string? receiver = null)
        {
            string value = names.Generated("res");
            cb.AppendLine($"var {Status} = new UniffiRustCallStatus();");
            if (result != null) cb.AppendLine($"{TypeHelper.ToFfiType(result)} {value};");
            Invoke(cb, entryPoint, result == null ? null : value, receiver);
            CheckStatus(cb, errorHandler);
            if (result != null) cb.AppendLine($"return {LiftResult(result, value)};");
        }

        internal void EmitConstructor(CSharpCodeBuilder cb, string entryPoint, string errorHandler, bool primary)
        {
            string ptr = primary ? "_pointer" : names.Generated("ptr");
            cb.AppendLine($"var {Status} = new UniffiRustCallStatus();");
            if (!primary) cb.AppendLine($"IntPtr {ptr};");
            Invoke(cb, entryPoint, ptr);
            CheckStatus(cb, errorHandler);
            if (!primary) cb.AppendLine($"return CreateInternal({ptr});");
        }

        private void Invoke(CSharpCodeBuilder cb, string entryPoint, string? target, string? receiver = null)
        {
            bool hasEmbeddedHandles = false;
            var lowered = new List<(string Type, string Name, string Lower, string Release)>();
            var callArgs = new List<string>();
            string? self = receiver == null ? null : names.Generated("selfPtr");
            if (self != null) callArgs.Add(self);
            for (int i = 0; i < inputs.Count; i++)
            {
                var input = inputs[i];
                string name = names[i];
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
            if (!isAsync) callArgs.Add($"ref {Status}");

            string assignment = target == null ? "" : $"{target} = ";
            string call = $"{assignment}_UniFFILib.{entryPoint}({string.Join(", ", callArgs)});";
            if (lowered.Count == 0 && receiver == null)
            {
                cb.AppendLine(call);
                return;
            }

            if (hasEmbeddedHandles) cb.AppendLine("var __pendingHandles = new LoweredHandles();");
            foreach (var value in lowered) cb.AppendLine($"{value.Type} {value.Name} = default;");
            if (self != null) cb.AppendLine($"IntPtr {self} = default;");
            using (cb.Block("try"))
            {
                foreach (var value in lowered) cb.AppendLine($"{value.Name} = {value.Lower};");
                if (self != null) cb.AppendLine($"{self} = CloneRustArcPtr();");
                cb.AppendLine(call);
            }
            // A normal return (including an FFI error status) transfers ownership to Rust.
            using (cb.Block("catch"))
            {
                var releases = new List<string>();
                if (receiver != null)
                    releases.Add($"if ({self} != IntPtr.Zero) FfiConverterType{receiver}.ReleasePointer({self});");
                for (int i = lowered.Count - 1; i >= 0; i--) releases.Add(lowered[i].Release);
                if (hasEmbeddedHandles) releases.Add("__pendingHandles.Release();");
                EmitReleases(cb, releases);
                cb.AppendLine("throw;");
            }
        }
    }
}
