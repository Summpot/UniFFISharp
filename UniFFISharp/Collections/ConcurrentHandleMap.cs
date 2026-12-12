using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using UniFFISharp.Exceptions;

namespace UniFFISharp.Collections;

/// <summary>
/// Lock-free generational handles for managed objects. The high 32 bits hold a
/// nonzero version, the low bit is always one and the intervening bits identify
/// the slot. Reads and removals validate both the slot and the version.
/// Slots are recycled through tagged free lists without allocating a new object.
/// </summary>
public sealed class ConcurrentHandleMap<T> where T : class
{
    private const int ChunkShift = 10;          // 1024 slots per chunk
    private const int ChunkSize = 1 << ChunkShift;
    private const int ChunkMask = ChunkSize - 1;
    private const int MaxChunks = 1024;          // Up to 1,048,576 concurrent live handles
    private const int NoSlot = -1;

    [StructLayout(LayoutKind.Sequential)]
    private struct SlotEntry
    {
        public int Version;
        public int NextFree;
        public T? Target;
    }

    private static SlotEntry[] CreateChunk()
    {
        var entries = new SlotEntry[ChunkSize];
        foreach (ref var entry in entries.AsSpan())
        {
            entry.Version = 1;
            entry.NextFree = NoSlot;
        }
        return entries;
    }

    private readonly SlotEntry[]?[] _chunks = new SlotEntry[MaxChunks][];
    private readonly SlotEntry[] _rootEntries;
    private int _allocatedSlots;

    // All threads can steal free slots, while independent producers normally update
    // different cache lines. Each head contains the slot index and an ABA counter.
    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct FreeList
    {
        public long Head;
    }

    private const int FreeListCount = 16;
    private readonly FreeList[] _freeLists = new FreeList[FreeListCount];

    public ConcurrentHandleMap()
    {
        foreach (ref var list in _freeLists.AsSpan()) list.Head = Pack(0, NoSlot);
        _rootEntries = CreateChunk();
        _chunks[0] = _rootEntries;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long Pack(uint tag, int slot) => ((long)tag << 32) | (uint)slot;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int UnpackSlot(long head) => (int)(head & 0xFFFFFFFFL);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint UnpackTag(long head) => (uint)(head >> 32);

    // Insertion can allocate a new chunk. Free lists only contain already allocated slots.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref SlotEntry EntryForSlot(int slot)
    {
        var entries = slot < ChunkSize ? _rootEntries : GetOrCreateChunk(slot >> ChunkShift);
        return ref entries[slot & ChunkMask];
    }

    // A foreign handle may be stale, malformed or refer to an unallocated chunk.
    // Resolution must never create a chunk. Generation zero marks a removal in progress.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private SlotEntry[]? Resolve(ulong handle, out int slot, out int version)
    {
        slot = (int)(unchecked((uint)handle) >> 1);
        version = unchecked((int)(handle >> 32));
        if ((handle & 1) == 0 || version == 0) return null;
        if (slot < ChunkSize) return _rootEntries;

        int index = slot >> ChunkShift;
        return index < MaxChunks ? Volatile.Read(ref _chunks[index]) : null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryPopFreeSlot(out int slot)
    {
        int preferred = Environment.CurrentManagedThreadId & (FreeListCount - 1);
        for (int offset = 0; offset < FreeListCount; offset++)
        {
            ref long head = ref _freeLists[(preferred + offset) & (FreeListCount - 1)].Head;
            if (TryPop(ref head, out slot)) return true;
        }
        slot = NoSlot;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool TryPop(ref long head, out int slot)
    {
        var spinner = new SpinWait();
        while (true)
        {
            long currentHead = Volatile.Read(ref head);
            slot = UnpackSlot(currentHead);
            if (slot == NoSlot)
            {
                return false;
            }

            uint tag = UnpackTag(currentHead);
            int next = EntryForSlot(slot).NextFree;

            long newHead = Pack(tag + 1, next);
            if (Interlocked.CompareExchange(ref head, newHead, currentHead) == currentHead)
            {
                return true;
            }

            spinner.SpinOnce();
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void PushFreeSlot(int slot)
    {
        ref long head = ref _freeLists[Environment.CurrentManagedThreadId & (FreeListCount - 1)].Head;
        var spinner = new SpinWait();
        while (true)
        {
            long currentHead = Volatile.Read(ref head);
            int oldHead = UnpackSlot(currentHead);
            uint tag = UnpackTag(currentHead);

            EntryForSlot(slot).NextFree = oldHead;

            long newHead = Pack(tag + 1, slot);
            if (Interlocked.CompareExchange(ref head, newHead, currentHead) == currentHead)
            {
                return;
            }

            spinner.SpinOnce();
        }
    }

    /// <summary>
    /// Inserts an object and returns a unique, generationally-versioned 64-bit handle.
    /// The lowest bit is always 1 (odd handle) to satisfy UniFFI FFI alignment requirements.
    /// Reusing an existing slot requires no heap allocation.
    /// </summary>
    public ulong Insert(T obj)
    {
        ArgumentNullException.ThrowIfNull(obj);

        if (!TryPopFreeSlot(out int slot)) slot = AllocateSlot();

        ref SlotEntry entry = ref EntryForSlot(slot);
        Volatile.Write(ref entry.Target, obj);
        int version = Volatile.Read(ref entry.Version);
        return ((ulong)(uint)version << 32) | ((ulong)(uint)slot << 1) | 1UL;
    }

    private int AllocateSlot()
    {
        // Do not advance the high-water mark on a failed capacity check.
        int slot;
        do
        {
            slot = Volatile.Read(ref _allocatedSlots);
            if (slot >= MaxChunks * ChunkSize)
                throw new InternalException("ConcurrentHandleMap: Maximum handle capacity exceeded");
        }
        while (Interlocked.CompareExchange(ref _allocatedSlots, slot + 1, slot) != slot);
        return slot;
    }

    /// <summary>
    /// Looks up the current target in constant time without allocating a chunk.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGet(ulong handle, [NotNullWhen(true)] out T? result)
    {
        var entries = Resolve(handle, out int slot, out int version);
        if (entries != null)
        {
            ref SlotEntry entry = ref entries[slot & ChunkMask];
            // A remove and reuse can occur between the two reads.
            if (Volatile.Read(ref entry.Version) == version)
            {
                T? target = Volatile.Read(ref entry.Target);
                if (target != null && Volatile.Read(ref entry.Version) == version)
                {
                    result = target;
                    return true;
                }
            }
        }
        result = null;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public T Get(ulong handle)
    {
        if (TryGet(handle, out var result))
        {
            return result;
        }
        ThrowInvalidHandle(handle);
        return default!;
    }

    [DoesNotReturn]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowInvalidHandle(ulong handle)
    {
        throw new InternalException($"ConcurrentHandleMap: Invalid or expired handle {handle}");
    }

    /// <summary>
    /// Removes the object associated with the handle.
    /// Increments the generation version, invalidating this handle, and returns the slot to the free pool.
    /// Removal does not allocate.
    /// </summary>
    public bool Remove(ulong handle, [NotNullWhen(true)] out T? result)
    {
        var entries = Resolve(handle, out int slot, out int version);
        if (entries == null)
        {
            result = null;
            return false;
        }

        ref SlotEntry entry = ref entries[slot & ChunkMask];
        // Claim this generation before clearing Target. A delayed duplicate removal
        // must never clear the next occupant after a different thread reuses the slot.
        if (Volatile.Read(ref entry.Target) == null ||
            Interlocked.CompareExchange(ref entry.Version, 0, version) != version)
        {
            result = null;
            return false;
        }
        result = entry.Target!;
        Volatile.Write(ref entry.Target, null);
        int nextVersion = unchecked(version + 1);
        Volatile.Write(ref entry.Version, nextVersion == 0 ? 1 : nextVersion);
        PushFreeSlot(slot);
        return true;
    }

    public bool Remove(ulong handle)
    {
        return Remove(handle, out _);
    }

    private SlotEntry[] GetOrCreateChunk(int index)
    {
        var entries = Volatile.Read(ref _chunks[index]);
        if (entries != null) return entries;
        var created = CreateChunk();
        return Interlocked.CompareExchange(ref _chunks[index], created, null) ?? created;
    }
}
