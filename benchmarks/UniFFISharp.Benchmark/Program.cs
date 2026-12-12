using BenchmarkDotNet.Running;

namespace UniFFISharp.Diplomat.Benchmark;

public static partial class Program
{
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0].Equals("--verify", StringComparison.OrdinalIgnoreCase))
        {
            RunVerification();
            return;
        }

        Console.WriteLine("=================================================================================================");
        Console.WriteLine(" UniFFISharp (UniFFI) vs UniFFISharp (BoltFFI) vs Diplomat vs CsBindgen vs Interoptopus .NET Interop Benchmark Suite");
        Console.WriteLine("=================================================================================================");
        Console.WriteLine("Frameworks compared:");
        Console.WriteLine("  1. UniFFISharp (UniFFI)   : Roslyn source-generated, RustBuffer wire protocol, auto-cargo");
        Console.WriteLine("  2. UniFFISharp (BoltFFI)  : High performance BoltFFI engine, direct primitives, SuppressGCTransition");
        Console.WriteLine("  3. Diplomat               : C-ABI bindings, repr(C) value types, RustHandle, Writeable");
        Console.WriteLine("  4. CsBindgen              : Raw C-ABI P/Invoke generator (Cysharp), direct pointer/struct calls");
        Console.WriteLine("  5. Interoptopus           : Zero-copy C-ABI generator, native Tokio async tasks, typed services");
        Console.WriteLine();
        Console.WriteLine("Hint: Run with '--job short' for quick benchmark runs.");
        Console.WriteLine("      Run with '--verify' to run functional equivalence tests.");
        Console.WriteLine("=================================================================================================");
        Console.WriteLine();

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Report(
        string scenario, object uniffi, object bolt, object diplomat, object csBindgen, object interoptopus)
    {
        Console.WriteLine($"[✓] {scenario}: UniFFISharp (UniFFI)={uniffi}, UniFFISharp (BoltFFI)={bolt}, " +
            $"Diplomat={diplomat}, CsBindgen={csBindgen}, Interoptopus={interoptopus}");
    }

    public static void RunVerification()
    {
        Console.WriteLine("=== Verifying UniFFISharp (UniFFI), UniFFISharp (BoltFFI), Diplomat, CsBindgen & Interoptopus ===");

        VerifyScalars();
        VerifyTextAndBytes();
        VerifyRecords();
        VerifyObjectsAndErrors();
        VerifyCallbacksAndFutures();

        Console.WriteLine("\n ALL FIVE IMPLEMENTATIONS (UniFFISharp (UniFFI), UniFFISharp (BoltFFI), Diplomat, CsBindgen, Interoptopus) PASSED FUNCTIONAL VERIFICATION!");
    }
}
