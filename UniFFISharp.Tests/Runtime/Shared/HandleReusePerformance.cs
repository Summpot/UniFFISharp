using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UniFFISharp.Collections;
using Xunit;

namespace UniFFISharp.Tests;

public partial class PerformanceOptimizationTests
{
    [Fact]
    public void ExitedThreadsReturnAllSlotsToTheMap()
    {
        var map = new ConcurrentHandleMap<object>();
        var item = new object();
        for (int i = 0; i < 16; i++)
        {
            var worker = new Thread(() =>
            {
                var handles = Enumerable.Range(0, 4).Select(_ => map.Insert(item)).ToArray();
                foreach (var handle in handles) map.Remove(handle);
            });
            worker.Start();
            worker.Join();
        }
        var reused = Enumerable.Range(0, 4).Select(_ => (uint)map.Insert(item) >> 1).OrderBy(x => x);
        Assert.Equal(new uint[] { 0, 1, 2, 3 }, reused);
    }

    [Fact]
    public void ConcurrentHandleMap_IsolatesMapsAndZeroAllocates()
    {
        var mapA = new ConcurrentHandleMap<string>();
        var mapB = new ConcurrentHandleMap<string>();

        // Warm up the insert/remove path
        ulong warm = mapA.Insert("warm");
        Assert.True(mapA.Remove(warm, out _));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++)
        {
            ulong h = mapA.Insert("item");
            Assert.True(mapA.TryGet(h, out var val));
            Assert.Same("item", val);
            Assert.True(mapA.Remove(h));
        }
        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0, after - before);

        // Reuse independent free lists across maps
        var handlesA = new List<ulong>();
        for (int i = 0; i < 5; i++) handlesA.Add(mapA.Insert($"a{i}"));
        foreach (var h in handlesA) Assert.True(mapA.Remove(h));

        var handlesB = new List<ulong>();
        for (int i = 0; i < 6; i++) handlesB.Add(mapB.Insert($"b{i}"));
        foreach (var h in handlesB) Assert.True(mapB.Remove(h));

        // Reinsert in mapA and mapB and ensure unique valid handles and no slot collisions
        var liveA = new HashSet<ulong>();
        var liveB = new HashSet<ulong>();
        for (int i = 0; i < 16; i++)
        {
            ulong ha = mapA.Insert($"A_{i}");
            ulong hb = mapB.Insert($"B_{i}");
            Assert.True(liveA.Add(ha));
            Assert.True(liveB.Add(hb));
            Assert.Equal($"A_{i}", mapA.Get(ha));
            Assert.Equal($"B_{i}", mapB.Get(hb));
        }
        foreach (var h in liveA) Assert.True(mapA.Remove(h));
        foreach (var h in liveB) Assert.True(mapB.Remove(h));
    }
}
