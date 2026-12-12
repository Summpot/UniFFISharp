using System;
using System.Threading;
using System.Threading.Tasks;
using System.Threading.Tasks.Sources;
using UniFFISharp.Collections;

namespace UniFFISharp.Async;

// The two ABIs have different handle and poll types. Each gets its own handle map
// and pool, but the rules for signalling, cancellation and reuse are identical.
internal sealed class FutureContinuation<THandle, TPoll> : IValueTaskSource<TPoll>
    where THandle : unmanaged
    where TPoll : unmanaged
{
    private readonly ConcurrentHandleMap<FutureContinuation<THandle, TPoll>> _active;
    private ManualResetValueTaskSourceCore<TPoll> _core = new() { RunContinuationsAsynchronously = true };
    private Action<THandle>? _cancel;
    private CancellationToken _token;
    private CancellationTokenRegistration _registration;
    private long _pendingId;
    private int _canceled;
    private bool _ready;

    internal THandle Handle { get; private set; }
    internal ulong CallbackData { get; private set; }

    private FutureContinuation(ConcurrentHandleMap<FutureContinuation<THandle, TPoll>> active) => _active = active;

    // Keep the thread-local slot on the non-generic ABI entry point.
    // A single in-flight call per thread can bypass the shared pool.
    internal sealed class Pool(int capacity, ConcurrentHandleMap<FutureContinuation<THandle, TPoll>> active)
    {
        private readonly FutureContinuation<THandle, TPoll>?[] _slots = new FutureContinuation<THandle, TPoll>?[capacity];
        private int _next;

        private ref FutureContinuation<THandle, TPoll>? NextSlot() =>
            ref _slots[(uint)Interlocked.Increment(ref _next) % (uint)_slots.Length];

        internal FutureContinuation<THandle, TPoll> Rent(ref FutureContinuation<THandle, TPoll>? cached,
            THandle handle, Action<THandle>? cancel, CancellationToken token)
        {
            var state = cached ?? Interlocked.Exchange(ref NextSlot(), null) ?? new FutureContinuation<THandle, TPoll>(active);
            cached = null;
            state.Handle = handle;
            state._cancel = cancel;
            state._token = token;
            return state;
        }

        internal void Release(ref FutureContinuation<THandle, TPoll>? cached, FutureContinuation<THandle, TPoll> state, Action<THandle> free)
        {
            if (!state.Release(free)) return;
            if (cached == null) cached = state;
            else Interlocked.CompareExchange(ref NextSlot(), state, null);
        }
    }

    internal ValueTask<TPoll> BeginPoll()
    {
        if (CallbackData == 0)
        {
            CallbackData = _active.Insert(this);
            if (_token.CanBeCanceled)
            {
                _registration = _token.Register(static state => ((FutureContinuation<THandle, TPoll>)state!).OnCanceled(), this);
            }
        }
        else
        {
            _core.Reset();
        }

        Volatile.Write(ref _pendingId, unchecked((long)CallbackData));
        _token.ThrowIfCancellationRequested();
        return new ValueTask<TPoll>(this, _core.Version);
    }

    internal static void Signal(ConcurrentHandleMap<FutureContinuation<THandle, TPoll>> active, ulong data, TPoll result)
    {
        try
        {
            // A callback can pause between lookup and signalling while a completed
            // state is reused. Claim the generation, not just a boolean flag.
            long id = unchecked((long)data);
            if (active.TryGet(data, out var state) && Interlocked.CompareExchange(ref state._pendingId, 0, id) == id)
                state._core.SetResult(result);
        }
        catch
        {
            // Never propagate a managed exception through a native callback.
        }
    }

    internal void RequestCancel()
    {
        if (Interlocked.Exchange(ref _canceled, 1) == 0)
            _cancel?.Invoke(Handle);
    }

    private void OnCanceled()
    {
        try { RequestCancel(); } catch { }
        if (Interlocked.Exchange(ref _pendingId, 0) != 0)
        {
            try { _core.SetException(new OperationCanceledException(_token)); } catch { }
        }
    }

    internal void FinishPolling(bool unregisterCancellation)
    {
        _ready = true;
        if (unregisterCancellation)
        {
            _registration.Dispose();
            _registration = default;
        }
    }

    private bool Release(Action<THandle> free)
    {
        _registration.Dispose();
        if (CallbackData != 0) _active.Remove(CallbackData);
        free(Handle);
        if (!_ready || _canceled != 0) return false;

        Handle = default;
        CallbackData = 0;
        _cancel = null;
        _token = default;
        _registration = default;
        _ready = false;
        _core.Reset();
        return true;
    }

    public TPoll GetResult(short token) => _core.GetResult(token);
    public ValueTaskSourceStatus GetStatus(short token) => _core.GetStatus(token);
    public void OnCompleted(Action<object?> continuation, object? state, short token, ValueTaskSourceOnCompletedFlags flags) =>
        _core.OnCompleted(continuation, state, token, flags);
}
