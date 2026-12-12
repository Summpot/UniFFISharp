using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiStreamLifetimeTests
{
    private const ulong Handle = ulong.MaxValue - 1;
    private readonly List<(string Op, ulong Handle)> calls = [];

    private IAsyncEnumerable<int> Read(Func<ulong> subscribe, Func<int[]> pop, Func<int>? wait = null,
        bool failCleanup = false) =>
        BoltFfiStreamHelper.ReadAll(subscribe, (handle, max) =>
        {
            calls.Add(("pop", handle));
            Assert.Equal((nuint)3, max);
            return pop();
        }, (handle, timeout) =>
        {
            calls.Add(("wait", handle));
            Assert.Equal(0, timeout);
            return wait?.Invoke() ?? -1;
        }, handle =>
        {
            calls.Add(("unsubscribe", handle));
            if (failCleanup) throw new IOException("unsubscribe");
        }, handle =>
        {
            calls.Add(("free", handle));
            if (failCleanup) throw new IOException("free");
        }, batchSize: 3);

    [Fact]
    public async Task ZeroAndFailedSubscriptionsOwnNoHandle()
    {
        var empty = Read(() => 0, () => [1]);
        await foreach (int _ in empty) Assert.Fail("Unexpected item");
        await Assert.ThrowsAsync<IOException>(async () =>
        {
            await foreach (int _ in Read(() => throw new IOException(), () => [1])) Assert.Fail("Unexpected item");
        });
        Assert.Empty(calls);
    }

    [Fact]
    public async Task EachEnumerationOwnsOneSubscriptionEvenOnEarlyExit()
    {
        ulong current = 0;
        var items = Read(() => ++current, () => [1, 2, 3]);
        Assert.Equal(0UL, current);
        for (int i = 0; i < 2; i++)
        {
            await foreach (int item in items)
            {
                Assert.Equal(1, item);
                break;
            }
        }
        Assert.Equal([("pop", 1UL), ("unsubscribe", 1UL), ("free", 1UL),
                      ("pop", 2UL), ("unsubscribe", 2UL), ("free", 2UL)], calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CleanupFailuresDoNotReplaceTheReadFailure(bool duringWait)
    {
        var failure = new InvalidDataException();
        var items = Read(() => Handle, () => duringWait ? [] : throw failure, () => throw failure, failCleanup: true);
        var thrown = await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (int _ in items) Assert.Fail("Unexpected item");
        });
        Assert.Same(failure, thrown);
        if (duringWait) Assert.Equal(("wait", Handle), calls[1]);
        Assert.Equal([("unsubscribe", Handle), ("free", Handle)], calls.GetRange(calls.Count - 2, 2));
        Assert.Equal(duringWait ? 4 : 3, calls.Count);
    }

    [Fact]
    public async Task CancellationDuringTheEmptyProbeReleasesTheSubscriptionBeforePollingAgain()
    {
        using var cancellation = new CancellationTokenSource();
        var items = Read(() => Handle, () => [], () =>
        {
            cancellation.Cancel();
            return 0;
        });
        await foreach (int _ in items.WithCancellation(cancellation.Token)) Assert.Fail("Unexpected item");
        Assert.Equal([("pop", Handle), ("wait", Handle), ("unsubscribe", Handle), ("free", Handle)], calls);
    }

    [Fact]
    public async Task AReadyProbeAfterYieldResumesReadingUntilClosed()
    {
        int pops = 0, probes = 0;
        var items = Read(() => Handle, () => ++pops == 2 ? [7, 8] : [], () => ++probes switch
        {
            1 => 0,
            2 => 1,
            _ => -1
        });
        var values = new List<int>();
        await foreach (int item in items) values.Add(item);
        Assert.Equal([7, 8], values);
        Assert.Equal([("pop", Handle), ("wait", Handle), ("wait", Handle), ("pop", Handle),
                      ("pop", Handle), ("wait", Handle), ("unsubscribe", Handle), ("free", Handle)], calls);
    }
}
