using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public partial class BoltFfiRuntimeTests
{
    [Fact]
    public async Task BoltFfiAsync_CallAsync_PollsAndCompletesSuccessfully()
    {
        int pollCount = 0;
        nint dummyFuture = (nint)12345;

        var task = BoltFfiAsync.CallAsync<int>(
            start: () => dummyFuture,
            poll: (future, cbData, cb) =>
            {
                pollCount++;
                if (pollCount == 1)
                {
                    // Cooperative async continuation callback invocation
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        unsafe
                        {
                            ((delegate* unmanaged[Cdecl]<ulong, sbyte, void>)cb)(cbData, 0);
                        }
                    });
                }
            },
            complete: future =>
            {
                Assert.Equal(dummyFuture, future);
                return 42;
            },
            cancel: _ => { },
            free: _ => { },
            cancellationToken: CancellationToken.None);

        int result = await task;
        Assert.Equal(42, result);
        Assert.True(pollCount >= 1);
    }

    [Fact]
    public async Task BoltFfiAsync_CallAsync_ThrowsOnCancellation()
    {
        nint dummyFuture = (nint)54321;
        bool cancelledCalled = false;
        bool freedCalled = false;
        using var cts = new CancellationTokenSource();

        var task = BoltFfiAsync.CallAsync<int>(
            start: () => dummyFuture,
            poll: (future, cbData, cb) =>
            {
                // Do not complete, trigger cancellation
                cts.Cancel();
            },
            complete: _ => 0,
            cancel: future =>
            {
                cancelledCalled = true;
            },
            free: future =>
            {
                freedCalled = true;
            },
            cancellationToken: cts.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await task);
        Assert.True(cancelledCalled);
        Assert.True(freedCalled);
    }

    [Fact]
    public void BoltFfiAsync_ThrowIfStatus_ThrowsBoltFfiExceptionOnFailure()
    {
        var status = new FfiStatus
        {
            Code = 2
        };

        var ex = Assert.Throws<BoltFfiException>(() => BoltFfiAsync.ThrowIfStatus(status));
        Assert.Equal(2, ex.StatusCode);
        Assert.Contains("status code 2", ex.Message);
    }

    [Fact]
    public async Task BoltFfiStreamHelper_ReadsAllItemsUntilExhausted()
    {
        ulong streamHandle = 999;
        int batchIndex = 0;
        bool unsubscribed = false;
        bool freed = false;

        var items = new List<string>();
        await foreach (var item in BoltFfiStreamHelper.ReadAll<string>(
            subscribe: () => streamHandle,
            popBatch: (handle, max) =>
            {
                batchIndex++;
                if (batchIndex == 1)
                {
                    return new[] { "item1", "item2" };
                }
                if (batchIndex == 2)
                {
                    return new[] { "item3" };
                }
                return Array.Empty<string>();
            },
            wait: (handle, max) =>
            {
                return batchIndex >= 2 ? -1 : 0;
            },
            unsubscribe: handle => unsubscribed = true,
            free: handle => freed = true))
        {
            items.Add(item);
        }

        Assert.Equal(new[] { "item1", "item2", "item3" }, items);
        Assert.True(unsubscribed);
        Assert.True(freed);
    }
}
