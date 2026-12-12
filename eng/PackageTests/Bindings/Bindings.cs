public static class Bindings
{
    public static long Uni() => UniffiBench.UniffiBenchMethods.BenchAddI64(10, 32);
    public static long Bolt() => UniffiBench.Bolt.UniffiBenchMethods.BenchAddI64(9, 33);
}
