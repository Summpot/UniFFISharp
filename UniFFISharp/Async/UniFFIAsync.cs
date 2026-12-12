using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.Callbacks;
using UniFFISharp.Collections;
using UniFFISharp.Helpers;
using UniFFISharp.Types;
using FutureState = UniFFISharp.Async.FutureContinuation<ulong, byte>;

namespace UniFFISharp.Async;

[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
public delegate void UniFfiFutureCallback(ulong continuationHandle, byte pollResult);

public sealed class UniffiForeignFutureHandle : IDisposable
{
    private const int StatePending = 0;
    private const int StateCompleted = 1;
    private const int StateDropped = 2;

    private CancellationTokenSource? _cts;
    private int _state;

    public CancellationTokenSource Cts
    {
        get
        {
            var existing = Volatile.Read(ref _cts);
            if (existing != null) return existing;

            var created = new CancellationTokenSource();
            var race = Interlocked.CompareExchange(ref _cts, created, null);
            if (race != null)
            {
                created.Dispose();
                return race;
            }

            if (Volatile.Read(ref _state) == StateDropped)
            {
                created.Cancel();
            }
            return created;
        }
    }

    public bool IsDropped => Volatile.Read(ref _state) == StateDropped;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryClaimCallback() => Interlocked.CompareExchange(ref _state, StateCompleted, StatePending) == StatePending;

    public void MarkDropped()
    {
        if (Interlocked.CompareExchange(ref _state, StateDropped, StatePending) == StatePending)
        {
            Volatile.Read(ref _cts)?.Cancel();
        }
    }

    public void InvokeCallbackOnce(Action invoke)
    {
        if (TryClaimCallback())
        {
            invoke();
        }
    }

    public void Dispose()
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        cts?.Dispose();
    }
}

public static class _UniFFIAsync
{
    public const byte UNIFFI_RUST_FUTURE_POLL_READY = 0;
    public const byte UNIFFI_RUST_FUTURE_POLL_WAKE = 1;

    public delegate F CompleteFuncDelegate<F>(ulong handle, ref UniffiRustCallStatus status);
    public delegate void CompleteActionDelegate(ulong handle, ref UniffiRustCallStatus status);

    private const int SharedPoolCapacity = 32;
    private static readonly ConcurrentHandleMap<FutureState> Continuations = new();
    private static readonly FutureState.Pool Pool = new(SharedPoolCapacity, Continuations);

    [ThreadStatic]
    private static FutureState? t_cachedState;

    public static readonly ConcurrentHandleMap<UniffiForeignFutureHandle> ForeignFuturesMap = new();

    public static unsafe IntPtr ContinuationCallbackPointer => (IntPtr)(delegate* unmanaged[Cdecl]<ulong, byte, void>)&OnContinuationCallback;
    public static unsafe IntPtr DroppedCallbackPointer => (IntPtr)(delegate* unmanaged[Cdecl]<ulong, void>)&OnForeignFutureDropped;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnForeignFutureDropped(ulong handle)
    {
        try
        {
            if (ForeignFuturesMap.Remove(handle, out var futureHandle) && futureHandle != null)
            {
                futureHandle.MarkDropped();
            }
        }
        catch
        {
        }
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnContinuationCallback(ulong continuationHandle, byte pollResult) =>
        FutureState.Signal(Continuations, continuationHandle, pollResult);

    private static FutureState RentState(ulong handle, Action<ulong>? cancel, CancellationToken token) =>
        Pool.Rent(ref t_cachedState, handle, cancel, token);

    private static void ReleaseState(FutureState state, Action<ulong> free) =>
        Pool.Release(ref t_cachedState, state, free);

    private static ValueTask<byte> Poll(FutureState state, Action<ulong, IntPtr, ulong> poll)
    {
        var pending = state.BeginPoll();
        poll(state.Handle, ContinuationCallbackPointer, state.CallbackData);
        return pending;
    }

    private static void CheckStatus<E>(ref UniffiRustCallStatus status, CallStatusErrorHandler<E> handler, Action<RustBuffer>? free)
        where E : Exception
    {
        if (!status.IsSuccess()) UniffiHelpers.ThrowCallStatus(ref status, handler, free);
    }

    public static Task<T> UniffiRustCallAsync<T, F, E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteFuncDelegate<F> completeFunc,
        Action<ulong> freeFunc,
        Func<F, T> liftFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc = null,
        CancellationToken cancellationToken = default
    ) where E : Exception =>
        UniffiRustCallAsync(rustFuture, pollFunc, completeFunc, freeFunc, liftFunc, errorHandler, cancelFunc, cancellationToken, null);

    public static Task<T> UniffiRustCallAsync<T, F, E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteFuncDelegate<F> completeFunc,
        Action<ulong> freeFunc,
        Func<F, T> liftFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc,
        CancellationToken cancellationToken,
        Action<RustBuffer>? freeBuffer
    ) where E : Exception =>
        UniffiRustCallValueTaskAsync(
            rustFuture, pollFunc, completeFunc, freeFunc, liftFunc, errorHandler, cancelFunc, cancellationToken, freeBuffer
        ).AsTask();

    public static ValueTask<T> UniffiRustCallValueTaskAsync<T, F, E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteFuncDelegate<F> completeFunc,
        Action<ulong> freeFunc,
        Func<F, T> liftFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc = null,
        CancellationToken cancellationToken = default
    ) where E : Exception =>
        UniffiRustCallValueTaskAsync(rustFuture, pollFunc, completeFunc, freeFunc, liftFunc, errorHandler, cancelFunc, cancellationToken, null);

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder<>))]
    public static async ValueTask<T> UniffiRustCallValueTaskAsync<T, F, E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteFuncDelegate<F> completeFunc,
        Action<ulong> freeFunc,
        Func<F, T> liftFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc,
        CancellationToken cancellationToken,
        Action<RustBuffer>? freeBuffer
    ) where E : Exception
    {
        var state = RentState(rustFuture, cancelFunc, cancellationToken);
        try
        {
            while (await Poll(state, pollFunc).ConfigureAwait(false) != UNIFFI_RUST_FUTURE_POLL_READY) { }
            state.FinishPolling(unregisterCancellation: false);

            var status = new UniffiRustCallStatus();
            var result = completeFunc(rustFuture, ref status);
            CheckStatus(ref status, errorHandler, freeBuffer);
            return liftFunc(result);
        }
        finally
        {
            ReleaseState(state, freeFunc);
        }
    }

    public static Task UniffiRustCallAsync<E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteActionDelegate completeFunc,
        Action<ulong> freeFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc = null,
        CancellationToken cancellationToken = default
    ) where E : Exception =>
        UniffiRustCallAsync(rustFuture, pollFunc, completeFunc, freeFunc, errorHandler, cancelFunc, cancellationToken, null);

    public static Task UniffiRustCallAsync<E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteActionDelegate completeFunc,
        Action<ulong> freeFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc,
        CancellationToken cancellationToken,
        Action<RustBuffer>? freeBuffer
    ) where E : Exception =>
        UniffiRustCallValueTaskAsync(
            rustFuture, pollFunc, completeFunc, freeFunc, errorHandler, cancelFunc, cancellationToken, freeBuffer
        ).AsTask();

    public static ValueTask UniffiRustCallValueTaskAsync<E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteActionDelegate completeFunc,
        Action<ulong> freeFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc = null,
        CancellationToken cancellationToken = default
    ) where E : Exception =>
        UniffiRustCallValueTaskAsync(rustFuture, pollFunc, completeFunc, freeFunc, errorHandler, cancelFunc, cancellationToken, null);

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    public static async ValueTask UniffiRustCallValueTaskAsync<E>(
        ulong rustFuture,
        Action<ulong, IntPtr, ulong> pollFunc,
        CompleteActionDelegate completeFunc,
        Action<ulong> freeFunc,
        CallStatusErrorHandler<E> errorHandler,
        Action<ulong>? cancelFunc,
        CancellationToken cancellationToken,
        Action<RustBuffer>? freeBuffer
    ) where E : Exception
    {
        var state = RentState(rustFuture, cancelFunc, cancellationToken);
        try
        {
            while (await Poll(state, pollFunc).ConfigureAwait(false) != UNIFFI_RUST_FUTURE_POLL_READY) { }
            state.FinishPolling(unregisterCancellation: false);

            var status = new UniffiRustCallStatus();
            completeFunc(rustFuture, ref status);
            CheckStatus(ref status, errorHandler, freeBuffer);
        }
        finally
        {
            ReleaseState(state, freeFunc);
        }
    }
}
