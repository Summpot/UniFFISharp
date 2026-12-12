using System.Text;
using UniFfiBench = UniffiBench.UniffiBenchMethods;
using BoltBench = UniffiBench.Bolt.UniffiBenchMethods;
using DiplomatOps = DiplomatBench.BenchOps;
using CsBindgen = CsBindgenBench.CsBindgenNative;
using Interoptopus = InteroptopusBench.Interop;

namespace UniFFISharp.Diplomat.Benchmark;

public static partial class Program
{
    private static unsafe void VerifyTextAndBytes()
    {
        // String Length
        string testStr = "BenchmarkString-1234567890-你好世界🦀";
        byte[] testStrBytes = Encoding.UTF8.GetBytes(testStr);
        ulong uLen = UniFfiBench.BenchStringLength(testStr);
        ulong bLen = BoltBench.BenchStringLength(testStr);
        ulong dLen = DiplomatOps.BenchStringLength(testStr);
        ulong cLen;
        fixed (byte* p = testStrBytes)
        {
            cLen = CsBindgen.cs_bench_string_length(p, (nuint)testStrBytes.Length);
        }
        using var iUtf8 = InteroptopusBench.Utf8String.From(testStr);
        ulong iLen = Interoptopus.interop_bench_string_length(iUtf8);
        Require(uLen == (ulong)testStrBytes.Length && uLen == dLen && uLen == bLen && uLen == cLen && uLen == iLen, $"StringLength mismatch: {uLen} vs {bLen} vs {dLen} vs {cLen} vs {iLen}");
        Console.WriteLine($"[✓] StringLength: UniFFISharp (UniFFI)={uLen}, UniFFISharp (BoltFFI)={bLen}, Diplomat={dLen}, CsBindgen={cLen}, Interoptopus={iLen}");

        // String Greeting
        string uGreeting = UniFfiBench.BenchStringGreeting("World");
        string bGreeting = BoltBench.BenchStringGreeting("World");
        string dGreeting = DiplomatOps.BenchStringGreeting("World");
        byte[] worldBytes = Encoding.UTF8.GetBytes("World");
        string cGreeting;
        fixed (byte* p = worldBytes)
        {
            cGreeting = ReadOwnedString(CsBindgen.cs_bench_string_greeting(p, (nuint)worldBytes.Length));
        }
        using var iWorld = InteroptopusBench.Utf8String.From("World");
        using var iGreetingUtf8 = Interoptopus.interop_bench_string_greeting(iWorld);
        string iGreeting = iGreetingUtf8.String;
        Require(uGreeting == "Hello, World!" && uGreeting == dGreeting && uGreeting == bGreeting && uGreeting == cGreeting && uGreeting == iGreeting, $"Greeting mismatch: {uGreeting} vs {bGreeting} vs {cGreeting} vs {iGreeting}");
        Console.WriteLine($"[✓] StringGreeting: UniFFISharp (UniFFI)={uGreeting}, UniFFISharp (BoltFFI)={bGreeting}, Diplomat={dGreeting}, CsBindgen={cGreeting}, Interoptopus={iGreeting}");

        // String Roundtrip
        string uEcho = UniFfiBench.BenchStringRoundtrip("UniFFI-Diplomat");
        string bEcho = BoltBench.BenchStringRoundtrip("UniFFI-Diplomat");
        string dEcho = DiplomatOps.BenchStringRoundtrip("UniFFI-Diplomat");
        byte[] echoBytes = Encoding.UTF8.GetBytes("UniFFI-Diplomat");
        string cEcho;
        fixed (byte* p = echoBytes)
        {
            cEcho = ReadOwnedString(CsBindgen.cs_bench_string_roundtrip(p, (nuint)echoBytes.Length));
        }
        using var iEchoUtf8 = InteroptopusBench.Utf8String.From("UniFFI-Diplomat");
        using var iEchoRes = Interoptopus.interop_bench_string_roundtrip(iEchoUtf8);
        string iEcho = iEchoRes.String;
        Require(uEcho == "echo: UniFFI-Diplomat" && uEcho == dEcho && uEcho == bEcho && uEcho == cEcho && uEcho == iEcho, "Echo mismatch");
        Console.WriteLine($"[✓] StringRoundtrip: UniFFISharp (UniFFI)={uEcho}, UniFFISharp (BoltFFI)={bEcho}, Diplomat={dEcho}, CsBindgen={cEcho}, Interoptopus={iEcho}");

        // Sum Bytes
        byte[] bytes = new byte[] { 1, 2, 3, 4, 5, 10, 20, 30 };
        ulong uSum = UniFfiBench.BenchSumBytes(bytes);
        ulong bSum = BoltBench.BenchSumBytes(bytes);
        ulong dSum = DiplomatOps.BenchSumBytes(bytes);
        ulong cSum;
        fixed (byte* p = bytes)
        {
            cSum = CsBindgen.cs_bench_sum_bytes(p, (nuint)bytes.Length);
        }
        using var iSlice = InteroptopusBench.SliceByte.From(bytes);
        ulong iSum = Interoptopus.interop_bench_sum_bytes(iSlice);
        Require(uSum == 75 && uSum == dSum && uSum == bSum && uSum == cSum && uSum == iSum, $"SumBytes mismatch: {uSum} vs {bSum} vs {cSum} vs {iSum}");
        Console.WriteLine($"[✓] SumBytes: UniFFISharp (UniFFI)={uSum}, UniFFISharp (BoltFFI)={bSum}, Diplomat={dSum}, CsBindgen={cSum}, Interoptopus={iSum}");

        // Generate Bytes
        const int size = 32;
        byte[] uGen = UniFfiBench.BenchGenerateBytes(size);
        byte[] bGen = BoltBench.BenchGenerateBytes(size);
        using var dGen = DiplomatOps.BenchGenerateBytes(size);
        using var iVec = Interoptopus.interop_bench_generate_bytes(size);
        var cBuf = CsBindgen.cs_bench_generate_bytes(size);
        try
        {
            Require(uGen.Length == size && bGen.Length == size && dGen.Length == size && cBuf.len == size && iVec.Count == size, "GenerateBytes length mismatch");
            Require(cBuf.ptr != null, "GenerateBytes returned a null buffer");
            byte[] diplomatBytes = dGen.Clone();
            const byte expected = 42;
            for (int i = 0; i < size; i++)
            {
                Require(uGen[i] == expected && bGen[i] == expected && diplomatBytes[i] == expected &&
                    cBuf.ptr[i] == expected && iVec[i] == expected, $"GenerateBytes content mismatch at index {i}");
            }
            Console.WriteLine($"[✓] GenerateBytes: UniFFISharp (UniFFI)={uGen.Length}, UniFFISharp (BoltFFI)={bGen.Length}, Diplomat={dGen.Length}, CsBindgen={cBuf.len}, Interoptopus={iVec.Count}");
        }
        finally
        {
            CsBindgen.cs_bench_free_byte_buffer(cBuf);
        }
    }

    private static unsafe string ReadOwnedString(CsBindgenBench.ByteBuffer buffer)
    {
        try
        {
            return Encoding.UTF8.GetString(buffer.ptr, checked((int)buffer.len));
        }
        finally
        {
            CsBindgen.cs_bench_free_byte_buffer(buffer);
        }
    }
}
