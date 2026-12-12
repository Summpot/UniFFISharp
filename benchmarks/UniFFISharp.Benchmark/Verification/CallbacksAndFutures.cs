using UniffiBench;
using UniFfiBench = UniffiBench.UniffiBenchMethods;
using BoltBench = UniffiBench.Bolt.UniffiBenchMethods;
using Interoptopus = InteroptopusBench.Interop;

namespace UniFFISharp.Diplomat.Benchmark;

public static partial class Program
{
    private static void VerifyCallbacksAndFutures()
    {
        // Callback
        long uCbVal = UniFfiBench.BenchInvokeCallback(new UniVerifySimpleCb(), 10);
        long bCbVal = BoltBench.BoltBenchInvokeCallback(new BoltVerifySimpleCb(), 10);
        long iCbVal = Interoptopus.interop_bench_invoke_callback(val => val * 3, 10);
        Require(uCbVal == 30 && bCbVal == 30 && iCbVal == 30, $"Callback mismatch: UniFFISharp (UniFFI)={uCbVal}, UniFFISharp (BoltFFI)={bCbVal}, Interoptopus={iCbVal}");
        Console.WriteLine($"[✓] Callback: UniFFISharp (UniFFI)={uCbVal}, UniFFISharp (BoltFFI)={bCbVal}, Interoptopus={iCbVal}");

        // Async Service (Tokio native async)
        VerifyUniFFIAsync().WaitAsync(TimeSpan.FromSeconds(30)).GetAwaiter().GetResult();
        using var iAsync = InteroptopusBench.BenchAsyncService.Create();
        ulong iAsyncRes = iAsync.Compute(21, 10).GetAwaiter().GetResult();
        Require(iAsyncRes == 42, $"Async mismatch: {iAsyncRes}");
        Console.WriteLine($"[✓] AsyncService (Tokio): Interoptopus={iAsyncRes}");
    }

    private static async Task VerifyUniFFIAsync()
    {
        var immediate = await UniFfiBench.BenchAsyncComputeAsync(21, 0);
        var delayed = await UniFfiBench.BenchAsyncComputeAsync(21, 10);
        Require(immediate == 42 && delayed == 42, $"UniFFI async mismatch: {immediate}, {delayed}");

        using var stream = new BenchAsyncStreamEngine(3);
        int count = 0;
        await foreach (var item in stream)
        {
            Require(count < 3 && item.Id == count && item.Title == $"StreamEntity_{count}", "Stream item mismatch");
            count++;
        }
        Require(count == 3, $"Stream length mismatch: {count}");
        Console.WriteLine($"[✓] UniFFI async compute and stream ({count} items)");
    }

    private sealed class UniVerifySimpleCb : IBenchSimpleCallback
    {
        public long OnInvoke(long val) => val * 3;
    }

    private sealed class BoltVerifySimpleCb : UniffiBench.Bolt.IBoltSimpleCallback
    {
        public long OnInvoke(long val) => val * 3;
    }
}
