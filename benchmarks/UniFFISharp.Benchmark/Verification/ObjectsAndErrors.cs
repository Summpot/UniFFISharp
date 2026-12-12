using UniFfiBench = UniffiBench.UniffiBenchMethods;
using BoltBench = UniffiBench.Bolt.UniffiBenchMethods;
using DiplomatOps = DiplomatBench.BenchOps;
using CsBindgen = CsBindgenBench.CsBindgenNative;
using Interoptopus = InteroptopusBench.Interop;

namespace UniFFISharp.Diplomat.Benchmark;

public static partial class Program
{
    private static unsafe void VerifyObjectsAndErrors()
    {
        // Counter Object
        using var uCounter = new UniffiBench.BenchCounter(100);
        uCounter.Increment(50);
        ulong uCounterVal = uCounter.Get();

        using var bCounter = new UniffiBench.Bolt.BoltCounter(100);
        bCounter.Increment(50);
        ulong bCounterVal = bCounter.Get();

        using var dCounter = DiplomatBench.BenchCounter.New(100);
        dCounter.Increment(50);
        ulong dCounterVal = dCounter.Get();

        var cCounter = CsBindgen.cs_bench_counter_new(100);
        ulong cCounterVal;
        try
        {
            CsBindgen.cs_bench_counter_increment(cCounter, 50);
            cCounterVal = CsBindgen.cs_bench_counter_get(cCounter);
        }
        finally
        {
            CsBindgen.cs_bench_counter_destroy(cCounter);
        }

        using var iCounter = InteroptopusBench.BenchCounter.Create(100);
        iCounter.Increment(50);
        ulong iCounterVal = iCounter.Get();

        Require(uCounterVal == 150 && bCounterVal == 150 && dCounterVal == 150 && cCounterVal == 150 && iCounterVal == 150, "Counter mismatch");
        Report("Counter", uCounterVal, bCounterVal, dCounterVal, cCounterVal, iCounterVal);

        // Result Success
        long uSucc = UniFfiBench.BenchParsePositive(42);
        long bSucc = BoltBench.BoltBenchParsePositive(42);
        long dSucc = DiplomatOps.BenchParsePositive(42);
        var cSucc = CsBindgen.cs_bench_parse_positive(42);
        var iSucc = Interoptopus.interop_bench_parse_positive(42);
        Require(uSucc == 84 && bSucc == 84 && dSucc == 84 && cSucc.is_ok && cSucc.ok == 84 && iSucc.IsOk && iSucc.AsOk() == 84, "Result success mismatch");
        Report("ResultSuccess", uSucc, bSucc, dSucc, cSucc.ok, iSucc.AsOk());

        // Result Failure
        bool uThrew = false;
        try { UniFfiBench.BenchParsePositive(-5); }
        catch (UniffiBench.BenchError.InvalidValue) { uThrew = true; }

        bool bThrew = false;
        try { BoltBench.BoltBenchParsePositive(-5); }
        catch (UniFFISharp.Exceptions.UniffiException ex) when (ex.Message.Contains("Invalid value")) { bThrew = true; }

        bool dThrew = false;
        try { DiplomatOps.BenchParsePositive(-5); }
        catch (DiplomatBench.BenchErrorException) { dThrew = true; }

        var cFail = CsBindgen.cs_bench_parse_positive(-5);
        bool cThrew = !cFail.is_ok && cFail.err_code == 1;

        var iFail = Interoptopus.interop_bench_parse_positive(-5);
        bool iThrew = iFail.IsErr;

        Require(uThrew && bThrew && dThrew && cThrew && iThrew, "Result error mismatch");
        Report("ResultFailure", uThrew, bThrew, dThrew, cThrew, iThrew);
    }
}
