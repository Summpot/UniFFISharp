using System;
using System.Reflection;
using System.Text;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiStringBoundaryTests
{
    private static readonly MethodInfo Probe = Compile();

    private static MethodInfo Compile()
    {
        var model = new ComponentInterface { CrateName = "text", Namespace = "Text" };
        string source = GeneratedBindings.WithoutImports(CodeGenerator.Generate(model, "text.dll"), 3);
        return GeneratedBindings.Compile(source, """
            using System;
            using UniFFISharp.Types;
            namespace Text;
            internal static partial class _UniFFILib_text
            {
                private static IntPtr data;
                private static int frees;
                private static bool truncate;
                private static uint ffi_text_uniffi_contract_version() => 0;
                private static RustBuffer ffi_text_rustbuffer_alloc(ulong size, ref UniffiRustCallStatus status)
                {
                    if (size > 4096) throw new InvalidOperationException("Oversized allocation reached native code");
                    return new RustBuffer { data = _UniFFILib_text.data, capacity = truncate ? size - 1 : size };
                }
                private static void ffi_text_rustbuffer_free(RustBuffer buffer, ref UniffiRustCallStatus status) => frees++;

                public static unsafe (string, int) Check(string scenario, string value)
                {
                    // Back every short capacity with the full physical array. Count the
                    // release even on error, without freeing malformed native storage.
                    fixed (byte* memory = new byte[4096])
                    {
                        frees = 0;
                        truncate = scenario == "short";
                        data = (IntPtr)memory;
                        var converter = FfiConverterString.INSTANCE;
                        try
                        {
                            if (scenario == "negative") _ = Alloc(-1);
                            var buffer = converter.Lower(value);
                            if (scenario == "short") return ("write accepted", frees);
                            if (scenario == "null") buffer.data = IntPtr.Zero;
                            if (scenario == "overrun") buffer.capacity = buffer.len - 1;
                            if (scenario == "overflow") buffer.capacity = buffer.len = (1UL << 32) + 1;
                            if (scenario == "malformed") memory[0] = 0xff;
                            return (converter.Lift(buffer), frees);
                        }
                        catch (Exception ex)
                        {
                            if (truncate && memory[0] != 0) return ("wrote before checking capacity", frees);
                            return (ex.GetType().Name, frees);
                        }
                        finally { data = IntPtr.Zero; }
                    }
                }
            }
            """).GetType("Text._UniFFILib_text")!.GetMethod("Check")!;
    }

    [Theory]
    [InlineData("null", 1, "ArgumentException", 1)]
    [InlineData("overrun", 2, "ArgumentException", 1)]
    [InlineData("overflow", 1, "OverflowException", 1)]
    [InlineData("negative", 1, "OverflowException", 0)]
    [InlineData("short", 256, "StreamUnderflowException", 1)]
    [InlineData("short", 257, "StreamUnderflowException", 1)]
    public void InvalidBuffersFailBeforeReadingOrWriting(string scenario, int length, string error, int frees)
    {
        Assert.Equal((error, frees), Probe.Invoke(null, [scenario, new string('a', length)]));
    }

    [Fact]
    public void RawUtf8RoundTripsThroughBothEncodingPathsAndReleasesOnce()
    {
        Assert.Equal(("", 1), Probe.Invoke(null, ["valid", null]));
        Assert.Equal(("\ufffd", 1), Probe.Invoke(null, ["malformed", "a"]));
        foreach (string value in new[] { "", "\0", "你好🦀", new string('λ', 256), new string('λ', 257), "\ud800", new string('\udfff', 300) })
        {
            string expected = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(value));
            Assert.Equal((expected, 1), Probe.Invoke(null, ["valid", value]));
        }
    }
}
