using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    // Lowering produces an owned native value until the call transfers it to Rust.
    // Composite buffers can also contain handles that need separate rollback.
    private readonly struct Lowering
    {
        private readonly TypeKind kind;
        private readonly string converter;
        private readonly string? customType;
        internal string NativeType { get; }
        internal bool TracksHandles => kind is TypeKind.Record or TypeKind.Enum or TypeKind.Sequence
            or TypeKind.Map or TypeKind.Set or TypeKind.Option;

        internal Lowering(UniFFIType type, string crate, Func<string, string>? resolve)
        {
            kind = type.Kind;
            NativeType = TypeHelper.ToFfiType(type);
            converter = TypeHelper.ConverterClassName(type, crate, resolve);
            customType = kind == TypeKind.Custom ? TypeHelper.ToCSharpType(type, crate, resolve) : null;
        }

        internal string Lower(string value)
        {
            string tracking = TracksHandles ? ", ref __pendingHandles" : "";
            return $"{converter}.INSTANCE.Lower({value}{tracking})";
        }

        internal string? Release(string value, bool requireCustomFree = true)
        {
            string? release = kind switch
            {
                TypeKind.Interface => $"{converter}.ReleasePointer({value});",
                TypeKind.CallbackInterface => $"{converter}.handleMap.Remove({value});",
                TypeKind.String => $"_UniFFILib.Free({value});",
                // Free functions and constructors have always accepted custom converters
                // with only Lower. An opaque buffer has no known release operation.
                TypeKind.Custom when !requireCustomFree =>
                    $"if ((object){converter}.INSTANCE is FfiConverterRustBuffer<{customType}> __owner_{value}) __owner_{value}.Free({value});",
                _ when NativeType == "RustBuffer" => $"{converter}.INSTANCE.Free({value});",
                _ => null
            };
            if (release == null) return null;
            string resource = NativeType == "RustBuffer" ? value + ".data" : value;
            return $"if ({resource} != 0) {release}";
        }
    }

    // An exception from one cleanup must not skip any of the remaining releases.
    private static void EmitReleases(CSharpCodeBuilder cb, List<string> releases, int index = 0)
    {
        if (index >= releases.Count) return;
        if (index == releases.Count - 1)
        {
            cb.AppendLine(releases[index]);
            return;
        }
        using (cb.Block("try")) cb.AppendLine(releases[index]);
        using (cb.Block("finally")) EmitReleases(cb, releases, index + 1);
    }
}
