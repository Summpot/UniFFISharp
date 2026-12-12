using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

public static partial class CodeGenerator
{
    private static void GenerateLibraryClass(
        CSharpCodeBuilder cb,
        ComponentInterface ci,
        string crateNorm,
        string dllName,
        Func<string, string>? namespaceResolver = null,
        CodeGeneratorOptions? options = null,
        IReadOnlyList<Arbitration.CallbackImplementationInfo>? callbackImplementations = null)
    {
        options ??= new CodeGeneratorOptions();
        var symbols = new NativeSymbols(crateNorm);
        using (cb.Block($"internal static partial class _UniFFILib_{crateNorm}"))
        {
            cb.AppendLine("#if (IOS || MACCATALYST || TVOS) && UNIFFI_STATIC_LINK");
            cb.AppendLine("    private const string DllName = \"__Internal\";");
            cb.AppendLine("#else");
            cb.AppendLine($"    private const string DllName = \"{TypeHelper.EscapeStringLiteral(dllName)}\";");
            cb.AppendLine("#endif");
            cb.AppendLine();

            // Alloc / Free helpers
            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block("public static RustBuffer Alloc(int size)"))
            {
                cb.AppendLine("var status = new UniffiRustCallStatus();");
                cb.AppendLine($"var buf = {symbols.Alloc}((ulong)size, ref status);");
                cb.AppendLine("if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, NullCallStatusErrorHandler.INSTANCE, _UniFFILib.Free);");
                cb.AppendLine("if (buf.data == IntPtr.Zero) ThrowNullBuffer(size);");
                cb.AppendLine("return buf;");
            }
            cb.AppendLine();

            cb.AppendLine("[SkipLocalsInit]");
            using (cb.Block("public static void Free(RustBuffer buffer)"))
            {
                cb.AppendLine("if (buffer.data == IntPtr.Zero && buffer.capacity == 0) return;");
                cb.AppendLine("var status = new UniffiRustCallStatus();");
                cb.AppendLine($"{symbols.Release}(buffer, ref status);");
                cb.AppendLine("if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, NullCallStatusErrorHandler.INSTANCE, _UniFFILib.Free);");
            }
            cb.AppendLine();

            cb.AppendLine("[System.Diagnostics.CodeAnalysis.DoesNotReturn]");
            using (cb.Block("private static void ThrowNullBuffer(int size)"))
            {
                cb.AppendLine("throw new AllocationException(\"RustBuffer.Alloc returned null data pointer (size=\" + size + \")\");");
            }
            cb.AppendLine();

            // Static Constructor with verification & callback registration
            using (cb.Block($"static _UniFFILib_{crateNorm}()"))
            {
                cb.AppendLine("#if NETCOREAPP3_0_OR_GREATER || NET5_0_OR_GREATER");
                cb.AppendLine($"UniffiLibraryResolver.Register(typeof(_UniFFILib_{crateNorm}).Assembly, DllName, \"{symbols.ContractVersion}\");");
                cb.AppendLine("#endif");
                cb.AppendLine();
                cb.AppendLine("uniffiCheckContractApiVersion();");
                if (!options.SkipChecksums)
                {
                    cb.AppendLine("uniffiCheckApiChecksums();");
                }

                foreach (var cbi in ci.CallbackInterfaces)
                {
                    if (IsTypeSuppressed(options, cbi.Name, TypeHelper.ToPascalCase(cbi.Name))) continue;
                    cb.AppendLine($"RegisterCallback_{TypeHelper.ToPascalCase(cbi.Name)}();");
                }
            }
            cb.AppendLine();

            // Contract Version Check
            using (cb.Block("static void uniffiCheckContractApiVersion()"))
            {
                using (cb.Block("try"))
                {
                    cb.AppendLine($"_ = {symbols.ContractVersion}();");
                }
                using (cb.Block("catch (EntryPointNotFoundException)"))
                {
                    cb.AppendLine("// Scaffolding version symbol omitted; ignored.");
                }
            }
            cb.AppendLine();

            // Checksums Check
            using (cb.Block("static void uniffiCheckApiChecksums()"))
            {
                if (!options.SkipChecksums)
                {
                    bool firstChecksum = true;
                    foreach (var fn in ci.Functions)
                    {
                        if (fn.Checksum.HasValue)
                        {
                            using (cb.Block("try"))
                            {
                                string checkFn = symbols.Checksum(fn.Name);
                                cb.AppendLine($"var checksum = {checkFn}();");
                                cb.AppendLine($"if (checksum != {fn.Checksum.Value}) throw new UniffiContractChecksumException($\"Checksum mismatch for {TypeHelper.EscapeStringLiteral(fn.Name)}: expected {fn.Checksum.Value}, got {{checksum}}\");");
                            }
                            using (cb.Block("catch (EntryPointNotFoundException)"))
                            {
                                cb.AppendLine(firstChecksum ? "return;" : "// Checksum symbol omitted; ignored.");
                            }
                            firstChecksum = false;
                        }
                    }
                }
            }
            cb.AppendLine();

            GenerateNativeImports(cb, ci, symbols, options);

            // Callback Interfaces VTable & P/Invokes
            foreach (var cbi in ci.CallbackInterfaces)
            {
                if (IsTypeSuppressed(options, cbi.Name, TypeHelper.ToPascalCase(cbi.Name))) continue;
                GenerateCallbackLibrarySupport(cb, cbi, crateNorm, namespaceResolver, callbackImplementations);
            }
        }
        cb.AppendLine();
    }
}
