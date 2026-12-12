using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.Collections;
using FutureState = UniFFISharp.Async.FutureContinuation<nint, sbyte>;

namespace UniFFISharp.BoltFfi;

public static class BoltFfiAsync
{
    private const sbyte PollReady = 0;
    private const int StatusOk = 0;
    private const int StatusCancelled = 4;

    private const int SharedPoolCapacity = 32;
    private static readonly ConcurrentHandleMap<FutureState> Continuations = new();
    private static readonly FutureState.Pool Pool = new(SharedPoolCapacity, Continuations);

    [ThreadStatic]
    private static FutureState? t_cachedState;

    public static unsafe nint ContinuationPointer => (nint)(delegate* unmanaged[Cdecl]<ulong, sbyte, void>)&OnFutureContinuation;

    public static Task<T> CallAsync<T>(
        Func<nint> start,
        Action<nint, ulong, nint> poll,
        Func<nint, T> complete,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken = default) =>
        CallAsync<T>(start(), poll, complete, cancel, free, cancellationToken);

    public static Task<T> CallAsync<T>(
        nint futureHandle,
        Action<nint, ulong, nint> poll,
        Func<nint, T> complete,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken = default)
    {
        if (futureHandle == 0) ThrowNullFutureHandle();
        return CallAsyncCore(futureHandle, poll, static (future, state, _) => ((Func<nint, T>)state!)(future), complete, cancel, free, cancellationToken);
    }

    public static Task<T> CallAsync<T>(
        nint futureHandle,
        Action<nint, ulong, nint> poll,
        Func<nint, CancellationToken, T> complete,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken = default)
    {
        if (futureHandle == 0) ThrowNullFutureHandle();
        return CallAsyncCore(futureHandle, poll, static (future, state, ct) => ((Func<nint, CancellationToken, T>)state!)(future, ct), complete, cancel, free, cancellationToken);
    }

    private static async Task<T> CallAsyncCore<T>(
        nint futureHandle,
        Action<nint, ulong, nint> poll,
        Func<nint, object?, CancellationToken, T> invokeComplete,
        object? completeState,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken)
    {
        var state = Pool.Rent(ref t_cachedState, futureHandle, cancel, cancellationToken);
        try
        {
            sbyte pollResult;
            do
            {
                var pending = state.BeginPoll();
                poll(futureHandle, state.CallbackData, ContinuationPointer);
                pollResult = await pending.ConfigureAwait(false);
            }
            while (pollResult != PollReady);

            state.FinishPolling(unregisterCancellation: true);
            return invokeComplete(futureHandle, completeState, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The token callback may already have requested native cancellation.
            // A cancellation surfaced by completion alone still needs that request.
            state.RequestCancel();
            throw;
        }
        finally
        {
            Pool.Release(ref t_cachedState, state, free);
        }
    }

    public static Task CallAsyncVoid(
        Func<nint> start,
        Action<nint, ulong, nint> poll,
        Action<nint> complete,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken = default) =>
        CallAsyncVoid(start(), poll, complete, cancel, free, cancellationToken);

    public static Task CallAsyncVoid(
        nint futureHandle,
        Action<nint, ulong, nint> poll,
        Action<nint> complete,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken = default)
    {
        if (futureHandle == 0) ThrowNullFutureHandle();
        return CallAsyncCore(futureHandle, poll, static (future, state, _) =>
        {
            ((Action<nint>)state!)(future);
            return true;
        }, complete, cancel, free, cancellationToken);
    }

    public static Task CallAsyncVoid(
        nint futureHandle,
        Action<nint, ulong, nint> poll,
        Action<nint, CancellationToken> complete,
        Action<nint> cancel,
        Action<nint> free,
        CancellationToken cancellationToken = default)
    {
        if (futureHandle == 0) ThrowNullFutureHandle();
        return CallAsyncCore(futureHandle, poll, static (future, state, ct) =>
        {
            ((Action<nint, CancellationToken>)state!)(future, ct);
            return true;
        }, complete, cancel, free, cancellationToken);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowNullFutureHandle() =>
        throw new InvalidOperationException("Failed to start async operation: future handle is null");

    public static void ThrowIfStatus(FfiStatus status, CancellationToken cancellationToken = default)
    {
        if (status.code == StatusOk) return;
        ThrowStatusError(status.code, cancellationToken);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowStatusError(int code, CancellationToken cancellationToken)
    {
        if (code == StatusCancelled) throw new OperationCanceledException(cancellationToken);
        throw new BoltFfiException(code, $"FFI async completion failed with status code {code}");
    }

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
    private static void OnFutureContinuation(ulong callbackData, sbyte pollResult) =>
        FutureState.Signal(Continuations, callbackData, pollResult);
}
