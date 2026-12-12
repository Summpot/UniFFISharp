using UniNode = UniffiBench.BenchTaggedUnion;
using BoltNode = UniffiBench.Bolt.BenchTaggedUnion;

public static class Bindings
{
    public static long Uni() => UniffiBench.UniffiBenchMethods.BenchAddI64(10, 32);
    public static long Bolt() => UniffiBench.Bolt.UniffiBenchMethods.BenchAddI64(9, 33);

    public static void CheckTaggedUnions()
    {
#if NET11_0_OR_GREATER
        const bool native = true;
#else
        const bool native = false;
#endif
        if (typeof(UniNode).IsValueType != native || typeof(BoltNode).IsValueType != native)
            throw new System.InvalidOperationException("Unexpected tagged union representation.");

        // Rust sums absolute integers and UTF-8 byte counts through nested children.
        var uni = UniffiBench.UniffiBenchMethods.BenchEvalTaggedUnion(new UniNode.Nested([
            new UniNode.Integer(-34), new UniNode.Text("λ"), new UniNode.Pair("ab", "x"),
            new UniNode.Nested([new UniNode.Empty(), new UniNode.Integer(-3)])
        ]));
        var bolt = UniffiBench.Bolt.UniffiBenchMethods.BenchEvalTaggedUnion(new BoltNode.Nested([
            new BoltNode.Integer(-34), new BoltNode.Text("λ"), new BoltNode.Pair("ab", "x"),
            new BoltNode.Nested([new BoltNode.Empty(), new BoltNode.Integer(-3)])
        ]));
        if (uni != 42 || bolt != 42)
            throw new System.InvalidOperationException($"Unexpected tagged union results UniFFI={uni}, BoltFFI={bolt}.");
    }
}
