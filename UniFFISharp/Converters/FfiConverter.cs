using System;
using System.Runtime.CompilerServices;
using UniFFISharp.Exceptions;
using UniFFISharp.Streams;
using UniFFISharp.Types;

namespace UniFFISharp.Converters;

public abstract class FfiConverter<TCsType, TFfiType>
{
    public abstract TCsType Lift(TFfiType value);
    public abstract TFfiType Lower(TCsType value);
    public abstract TCsType Read(ref BigEndianStream stream);
    public abstract int AllocationSize(TCsType value);
    public abstract void Write(TCsType value, ref BigEndianStream stream);
}

public abstract class FfiConverterRustBuffer<TCsType> : FfiConverter<TCsType, RustBuffer>
{
    public abstract RustBuffer Alloc(int size);
    public abstract void Free(RustBuffer buffer);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override RustBuffer Lower(TCsType value)
    {
        var handles = new LoweredHandles();
        try
        {
            return Lower(value, ref handles);
        }
        catch
        {
            handles.Release();
            throw;
        }
    }

    public RustBuffer Lower(TCsType value, ref LoweredHandles handles)
    {
        var rbuf = Alloc(AllocationSize(value));
        try
        {
            var stream = rbuf.AsWriteableStream();
            stream.PendingHandles = handles;
            try
            {
                Write(value, ref stream);
            }
            finally
            {
                handles = stream.PendingHandles.GetValueOrDefault();
            }
            rbuf.len = checked((ulong)stream.Position);
            return rbuf;
        }
        catch
        {
            Free(rbuf);
            throw;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public override TCsType Lift(RustBuffer rbuf)
    {
        try
        {
            var stream = rbuf.AsStream();
            var item = Read(ref stream);
            if (stream.HasRemaining())
            {
                throw new InternalException("junk remaining in buffer after lifting, something is very wrong!!");
            }
            return item;
        }
        finally
        {
            Free(rbuf);
        }
    }
}
