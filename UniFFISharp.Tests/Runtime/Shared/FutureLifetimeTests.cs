using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.Async;
using UniFFISharp.BoltFfi;
using UniFFISharp.Helpers;
using UniFFISharp.Types;
using Xunit;

namespace UniFFISharp.Tests;

public class FutureLifetimeTests
{
    private static unsafe void Signal(bool bolt, nint callback, ulong data, byte signal)
    {
        if (bolt) ((delegate* unmanaged[Cdecl]<ulong, sbyte, void>)callback)(data, (sbyte)signal);
        else ((delegate* unmanaged[Cdecl]<ulong, byte, void>)callback)(data, signal);
    }

    private sealed class Call(bool bolt, bool returnsValue)
    {
        internal int Polls, Completions, Cancellations, Frees;
        internal Action<byte>? Continuation;
        internal Action<Action<byte>>? OnPoll;
        internal Action? OnComplete;
        internal Action? OnCancel;

        private void Poll(nint pointer, ulong data)
        {
            Interlocked.Increment(ref Polls);
            Continuation = code => Signal(bolt, pointer, data, code);
            OnPoll?.Invoke(Continuation);
        }

        private int Complete()
        {
            Interlocked.Increment(ref Completions);
            OnComplete?.Invoke();
            return 42;
        }

        private void Cancel()
        {
            Interlocked.Increment(ref Cancellations);
            OnCancel?.Invoke();
        }

        internal Task Start(CancellationToken token = default)
        {
            if (bolt)
            {
                void PollBolt(nint _, ulong data, nint pointer) => Poll(pointer, data);
                void FreeBolt(nint _) => Interlocked.Increment(ref Frees);
                return returnsValue
                    ? BoltFfiAsync.CallAsync<int>(7, PollBolt, (_, ct) => { Assert.Equal(token, ct); return Complete(); }, _ => Cancel(), FreeBolt, token)
                    : BoltFfiAsync.CallAsyncVoid(7, PollBolt, (_, ct) => { Assert.Equal(token, ct); Complete(); }, _ => Cancel(), FreeBolt, token);
            }

            void PollUni(ulong _, nint pointer, ulong data) => Poll(pointer, data);
            void FreeUni(ulong _) => Interlocked.Increment(ref Frees);
            var handler = NullCallStatusErrorHandler.INSTANCE;
            return returnsValue
                ? _UniFFIAsync.UniffiRustCallAsync(7, PollUni, (ulong _, ref UniffiRustCallStatus _) => Complete(),
                    FreeUni, static value => value, handler, _ => Cancel(), token)
                : _UniFFIAsync.UniffiRustCallAsync(7, PollUni, (ulong _, ref UniffiRustCallStatus _) => { Complete(); },
                    FreeUni, handler, _ => Cancel(), token);
        }
    }

    public static IEnumerable<object[]> Calls()
    {
        foreach (bool bolt in new[] { false, true })
        foreach (bool result in new[] { false, true })
            yield return [bolt, result];
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task CancellationBeforeOrDuringPollingCancelsAndFreesOnce(bool bolt, bool result)
    {
        foreach (bool before in new[] { false, true })
        {
            using var cts = new CancellationTokenSource();
            var call = new Call(bolt, result);
            if (before) cts.Cancel();
            Task pending = call.Start(cts.Token);
            if (!before) cts.Cancel();
            var canceled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(cts.Token, canceled.CancellationToken);
            call.Continuation?.Invoke(0);
            Assert.Equal(before ? 0 : 1, call.Polls);
            Assert.Equal(1, call.Cancellations);
            Assert.Equal(0, call.Completions);
            Assert.Equal(1, call.Frees);
        }
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task WakeThenReadyAndLateSignalsAreIsolated(bool bolt, bool result)
    {
        Action<byte>? stale = null;
        for (int i = 0; i < 64; i++)
        {
            var call = new Call(bolt, result);
            call.OnPoll = signal =>
            {
                stale?.Invoke(1);
                if (call.Polls == 1) signal(1);
                else if (call.Polls == 2) ThreadPool.QueueUserWorkItem(_ => signal(0));
                else throw new InvalidOperationException("Unexpected extra poll");
            };
            Task task = call.Start();
            await task.WaitAsync(TimeSpan.FromSeconds(5));
            if (result) Assert.Equal(42, await (Task<int>)task);
            Assert.Equal(2, call.Polls);
            Assert.Equal(1, call.Completions);
            Assert.Equal(0, call.Cancellations);
            Assert.Equal(1, call.Frees);
            stale = call.Continuation;
        }
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task PollAndCompletionFailuresReleaseWithoutCancel(bool bolt, bool result)
    {
        foreach (bool failBeforeReady in new[] { true, false })
        {
            var call = new Call(bolt, result)
            {
                OnPoll = signal =>
                {
                    if (failBeforeReady) throw new InvalidOperationException("poll");
                    signal(0);
                },
                OnComplete = () => throw new InvalidOperationException("complete")
            };
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => call.Start());
            Assert.Equal(failBeforeReady ? "poll" : "complete", failure.Message);
            Assert.Equal(0, call.Cancellations);
            Assert.Equal(failBeforeReady ? 0 : 1, call.Completions);
            Assert.Equal(1, call.Frees);
        }
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task CancellationRegistrationScopeMatchesTheNativeCompletionProtocol(bool bolt, bool result)
    {
        using var cts = new CancellationTokenSource();
        var call = new Call(bolt, result) { OnPoll = signal => signal(0), OnComplete = cts.Cancel };
        await call.Start(cts.Token);
        Assert.Equal(bolt ? 0 : 1, call.Cancellations);
        Assert.Equal(1, call.Completions);
        Assert.Equal(1, call.Frees);
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task FailingNativeCancellationDoesNotRepeatOrMaskTokenCancellation(bool bolt, bool result)
    {
        using var cts = new CancellationTokenSource();
        var call = new Call(bolt, result) { OnCancel = () => throw new InvalidOperationException("cancel") };
        Task task = call.Start(cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(1, call.Cancellations);
        Assert.Equal(1, call.Frees);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoltNativeCancellationWithoutTokenStillRequestsCancel(bool result)
    {
        var call = new Call(true, result)
        {
            OnPoll = signal => signal(0),
            OnComplete = () => throw new OperationCanceledException()
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.Start());
        Assert.Equal(1, call.Cancellations);
        Assert.Equal(1, call.Frees);
    }

    [Theory]
    [MemberData(nameof(Calls))]
    public async Task ConcurrentReadyAndCancellationReleaseEachHandleOnce(bool bolt, bool result)
    {
        async Task Race()
        {
            using var cts = new CancellationTokenSource();
            var call = new Call(bolt, result);
            Task pending = call.Start(cts.Token);
            var signal = call.Continuation!;
            await Task.WhenAll(Task.Run(cts.Cancel), Task.Run(() => signal(0)));
            try
            {
                await pending.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(1, call.Completions);
            }
            catch (OperationCanceledException canceled)
            {
                Assert.Equal(cts.Token, canceled.CancellationToken);
                Assert.Equal(0, call.Completions);
                Assert.Equal(1, call.Cancellations);
            }
            signal(0);
            Assert.InRange(call.Cancellations, 0, 1);
            Assert.Equal(1, call.Polls);
            Assert.Equal(1, call.Frees);
        }

        var calls = new Task[128];
        for (int i = 0; i < calls.Length; i++) calls[i] = Race();
        await Task.WhenAll(calls);
    }

    [Fact]
    public async Task BoltStartOverloadsPassTheOriginalHandleToEveryNativeOperation()
    {
        var operations = new List<nint>();
        void Poll(nint handle, ulong data, nint pointer)
        {
            operations.Add(handle);
            Signal(true, pointer, data, 0);
        }

        await BoltFfiAsync.CallAsyncVoid(() => 17, Poll, operations.Add, _ => Assert.Fail(), operations.Add);
        Assert.Equal(23, await BoltFfiAsync.CallAsync(() => 23, Poll,
            handle => { operations.Add(handle); return (int)handle; }, _ => Assert.Fail(), operations.Add));
        Assert.Equal(new nint[] { 17, 17, 17, 23, 23, 23 }, operations);
    }
}
