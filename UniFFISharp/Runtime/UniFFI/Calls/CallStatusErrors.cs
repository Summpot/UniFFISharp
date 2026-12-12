using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UniFFISharp.Exceptions;
using UniFFISharp.Types;

namespace UniFFISharp.Helpers;

public interface CallStatusErrorHandler<E> where E : Exception
{
    E Lift(RustBuffer errorBuf);
}

public sealed class NullCallStatusErrorHandler : CallStatusErrorHandler<UniffiException>
{
    public static readonly NullCallStatusErrorHandler INSTANCE = new();

    public UniffiException Lift(RustBuffer errorBuf)
    {
        return new UndeclaredErrorException("Library returned an error not declared in the UniFFI interface.");
    }
}

public static class UniffiHelpers
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ThrowCallStatus<E>(ref UniffiRustCallStatus status, CallStatusErrorHandler<E> errorHandler)
        where E : Exception => ThrowCallStatus(ref status, errorHandler, null);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ThrowCallStatus<E>(ref UniffiRustCallStatus status, CallStatusErrorHandler<E> errorHandler,
        Action<RustBuffer>? freeBuffer) where E : Exception
    {
        var buffer = status.error_buf;
        if (freeBuffer != null) status.error_buf = default;
        if (status.IsError() && errorHandler is not NullCallStatusErrorHandler)
        {
            // A declared error converter takes ownership, including on decode failure.
            throw errorHandler.Lift(buffer);
        }

        try
        {
            if (status.IsError()) throw errorHandler.Lift(buffer);
            if (status.IsPanic())
            {
                string message = "Rust panic";
                if (buffer.len != 0)
                {
                    try
                    {
                        _ = buffer.AsStream(); // Validate the native pointer and length.
                        message = Marshal.PtrToStringUTF8(buffer.data, checked((int)buffer.len))!;
                    }
                    catch (Exception ex)
                    {
                        message = $"Rust panic (failed to decode panic message: {ex.Message})";
                    }
                }
                throw new PanicException(message);
            }
            throw new InternalException($"Unknown rust call status: {status.code}");
        }
        finally
        {
            if (buffer.data != IntPtr.Zero) freeBuffer?.Invoke(buffer);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ThrowCallStatus(ref UniffiRustCallStatus status)
    {
        ThrowCallStatus(ref status, NullCallStatusErrorHandler.INSTANCE);
    }
}
