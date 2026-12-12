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
        Require(uLen == dLen && uLen == bLen && uLen == cLen && uLen == iLen, $"StringLength mismatch: {uLen} vs {bLen} vs {dLen} vs {cLen} vs {iLen}");
        Console.WriteLine($"[✓] StringLength: UniFFISharp (UniFFI)={uLen}, UniFFISharp (BoltFFI)={bLen}, Diplomat={dLen}, CsBindgen={cLen}, Interoptopus={iLen}");

        // String Greeting
        string uGreeting = UniFfiBench.BenchStringGreeting("World");
        string bGreeting = BoltBench.BenchStringGreeting("World");
        string dGreeting = DiplomatOps.BenchStringGreeting("World");
        byte[] worldBytes = Encoding.UTF8.GetBytes("World");
        string cGreeting;
        fixed (byte* p = worldBytes)
        {
            var buf = CsBindgen.cs_bench_string_greeting(p, (nuint)worldBytes.Length);
            cGreeting = Encoding.UTF8.GetString(buf.ptr, (int)buf.len);
            CsBindgen.cs_bench_free_byte_buffer(buf);
        }
        using var iWorld = InteroptopusBench.Utf8String.From("World");
        using var iGreetingUtf8 = Interoptopus.interop_bench_string_greeting(iWorld);
        string iGreeting = iGreetingUtf8.String;
        Require(uGreeting == dGreeting && uGreeting == bGreeting && uGreeting == cGreeting && uGreeting == iGreeting, $"Greeting mismatch: {uGreeting} vs {bGreeting} vs {cGreeting} vs {iGreeting}");
        Console.WriteLine($"[✓] StringGreeting: UniFFISharp (UniFFI)={uGreeting}, UniFFISharp (BoltFFI)={bGreeting}, Diplomat={dGreeting}, CsBindgen={cGreeting}, Interoptopus={iGreeting}");

        // String Roundtrip
        string uEcho = UniFfiBench.BenchStringRoundtrip("UniFFI-Diplomat");
        string bEcho = BoltBench.BenchStringRoundtrip("UniFFI-Diplomat");
        string dEcho = DiplomatOps.BenchStringRoundtrip("UniFFI-Diplomat");
        byte[] echoBytes = Encoding.UTF8.GetBytes("UniFFI-Diplomat");
        string cEcho;
        fixed (byte* p = echoBytes)
        {
            var buf = CsBindgen.cs_bench_string_roundtrip(p, (nuint)echoBytes.Length);
            cEcho = Encoding.UTF8.GetString(buf.ptr, (int)buf.len);
            CsBindgen.cs_bench_free_byte_buffer(buf);
        }
        using var iEchoUtf8 = InteroptopusBench.Utf8String.From("UniFFI-Diplomat");
        using var iEchoRes = Interoptopus.interop_bench_string_roundtrip(iEchoUtf8);
        string iEcho = iEchoRes.String;
        Require(uEcho == dEcho && uEcho == bEcho && uEcho == cEcho && iEcho.Contains("UniFFI-Diplomat"), "Echo mismatch");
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
        Require(uSum == dSum && uSum == bSum && uSum == cSum && uSum == iSum, $"SumBytes mismatch: {uSum} vs {bSum} vs {cSum} vs {iSum}");
        Console.WriteLine($"[✓] SumBytes: UniFFISharp (UniFFI)={uSum}, UniFFISharp (BoltFFI)={bSum}, Diplomat={dSum}, CsBindgen={cSum}, Interoptopus={iSum}");

        // Generate Bytes
        byte[] uGen = UniFfiBench.BenchGenerateBytes(32);
        byte[] bGen = BoltBench.BenchGenerateBytes(32);
        using var dGen = DiplomatOps.BenchGenerateBytes(32);
        using var iVec = Interoptopus.interop_bench_generate_bytes(32);
        var cBuf = CsBindgen.cs_bench_generate_bytes(32);
        CsBindgen.cs_bench_free_byte_buffer(cBuf);
        Require(uGen.Length == 32 && bGen.Length == 32 && dGen.Length == 32 && cBuf.len == 32 && iVec.Count == 32, "GenerateBytes length mismatch");
        Console.WriteLine($"[✓] GenerateBytes: UniFFISharp (UniFFI)={uGen.Length}, UniFFISharp (BoltFFI)={bGen.Length}, Diplomat={dGen.Length}, CsBindgen={cBuf.len}, Interoptopus={iVec.Count}");
    }
}
