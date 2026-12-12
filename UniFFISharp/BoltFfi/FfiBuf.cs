using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace UniFFISharp.BoltFfi;

[StructLayout(LayoutKind.Sequential)]
public struct FfiBuf
{
    public nint ptr;
    public nuint len;
    public nuint cap;
    public nuint align;

    public static FfiBuf Empty => default;

    public static unsafe FfiBuf FromBytes(byte[]? bytes)
    {
        int length = checked(sizeof(uint) + (bytes?.Length ?? 0));
        nint memory = Marshal.AllocHGlobal(length);
        try
        {
            WireEncoding.WriteBytes(new Span<byte>((void*)memory, length), bytes);
            return new FfiBuf { ptr = memory, len = (nuint)length, cap = (nuint)length, align = 1 };
        }
        catch
        {
            Marshal.FreeHGlobal(memory);
            throw;
        }
    }

    public static void Free(ref FfiBuf buf)
    {
        if (buf.ptr != 0)
        {
            Marshal.FreeHGlobal(buf.ptr);
            buf = default;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public byte[] ToArray() => new WireReader(this).ReadPayload("bytes payload", allowUnframed: true).ToArray();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public string ReadString() => Encoding.UTF8.GetString(new WireReader(this).ReadPayload("string payload", allowUnframed: true));
}
