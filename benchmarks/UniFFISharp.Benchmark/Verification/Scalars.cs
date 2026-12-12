using UniFfiBench = UniffiBench.UniffiBenchMethods;
using BoltBench = UniffiBench.Bolt.UniffiBenchMethods;
using DiplomatOps = DiplomatBench.BenchOps;
using CsBindgen = CsBindgenBench.CsBindgenNative;
using Interoptopus = InteroptopusBench.Interop;

namespace UniFFISharp.Diplomat.Benchmark;

public static partial class Program
{
    private static void VerifyScalars()
    {
        // NoOp
        UniFfiBench.BenchNoop();
        BoltBench.BenchNoop();
        DiplomatOps.BenchNoop();
        CsBindgen.cs_bench_noop();
        Interoptopus.interop_bench_noop();
        Console.WriteLine("[✓] NoOp passed");

        // Add Int64
        long uAdd = UniFfiBench.BenchAddI64(100, 200);
        long bAdd = BoltBench.BenchAddI64(100, 200);
        long dAdd = DiplomatOps.BenchAddI64(100, 200);
        long cAdd = CsBindgen.cs_bench_add_i64(100, 200);
        long iAdd = Interoptopus.interop_bench_add_i64(100, 200);
        Require(uAdd == 300 && bAdd == 300 && dAdd == 300 && cAdd == 300 && iAdd == 300, "Add mismatch");
        Console.WriteLine($"[✓] AddInt64: UniFFISharp (UniFFI)={uAdd}, UniFFISharp (BoltFFI)={bAdd}, Diplomat={dAdd}, CsBindgen={cAdd}, Interoptopus={iAdd}");

        // Scalar Math
        double uMath = UniFfiBench.BenchScalarMath(10, 20, 30.5f, 40.5, true);
        double bMath = BoltBench.BenchScalarMath(10, 20, 30.5f, 40.5, true);
        double dMath = DiplomatOps.BenchScalarMath(10, 20, 30.5f, 40.5, true);
        double cMath = CsBindgen.cs_bench_scalar_math(10, 20, 30.5f, 40.5, true);
        double iMath = Interoptopus.interop_bench_scalar_math(10, 20, 30.5f, 40.5, true);
        Require(Math.Abs(uMath - 202) < 1e-6 && Math.Abs(uMath - dMath) < 1e-6 && Math.Abs(uMath - bMath) < 1e-6 && Math.Abs(uMath - cMath) < 1e-6 && Math.Abs(uMath - iMath) < 1e-6, "ScalarMath mismatch");
        Console.WriteLine($"[✓] ScalarMath: UniFFISharp (UniFFI)={uMath}, UniFFISharp (BoltFFI)={bMath}, Diplomat={dMath}, CsBindgen={cMath}, Interoptopus={iMath}");
    }
}
