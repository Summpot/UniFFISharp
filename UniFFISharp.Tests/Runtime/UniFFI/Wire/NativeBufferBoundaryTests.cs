using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using UniFFISharp.Helpers;
using UniFFISharp.Converters;
using Xunit;
using UniFFISharp.Exceptions;
using UniFFISharp.Streams;
using UniFFISharp.Types;

namespace UniFFISharp.Tests;

public class RustBufferBoundaryTests
{
    private sealed class HandleConverter : FfiConverterRustBuffer<int>
    {
        public int FreedBuffers, FreedHandles;
        public override int AllocationSize(int value) => 8;
        public override RustBuffer Alloc(int size) => new() { capacity = (ulong)size, data = Marshal.AllocHGlobal(size) };
        public override void Free(RustBuffer buffer) { Marshal.FreeHGlobal(buffer.data); FreedBuffers++; }
        public override int Read(ref BigEndianStream stream) => throw new NotSupportedException();
        public override void Write(int value, ref BigEndianStream stream)
        {
            stream.WriteOwnedHandle(1, _ => FreedHandles++);
            if (value < 0) throw new InvalidOperationException();
        }
    }

    [Fact]
    public void FailedCompositeLoweringRollsBackEmbeddedHandles()
    {
        var converter = new HandleConverter();
        Assert.Throws<InvalidOperationException>(() => converter.Lower(-1));
        Assert.Equal((1, 1), (converter.FreedBuffers, converter.FreedHandles));

        var handles = new LoweredHandles();
        var first = converter.Lower(1, ref handles);
        try
        {
            Assert.Throws<InvalidOperationException>(() => converter.Lower(-1, ref handles));
        }
        finally
        {
            converter.Free(first);
            handles.Release();
        }
        Assert.Equal((3, 3), (converter.FreedBuffers, converter.FreedHandles));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void UnexpectedErrorsReleaseTheBufferOnce(int code, bool invalidLength)
    {
        var bytes = Encoding.UTF8.GetBytes("panic 🚀");
        var data = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, data, bytes.Length);
            var status = new UniffiRustCallStatus
            {
                code = (sbyte)code,
                error_buf = new RustBuffer { data = data, len = (ulong)bytes.Length, capacity = invalidLength ? 0 : (ulong)bytes.Length }
            };
            int releases = 0;
            var error = Record.Exception(() => UniffiHelpers.ThrowCallStatus(ref status, NullCallStatusErrorHandler.INSTANCE, buf =>
            {
                Assert.Equal(data, buf.data);
                releases++;
            }));
            if (code == 1) Assert.IsType<UndeclaredErrorException>(error);
            else
            {
                Assert.IsType<PanicException>(error);
                Assert.Contains(invalidLength ? "failed to decode" : "panic 🚀", error.Message);
            }
            Assert.Equal(1, releases);
            Assert.Equal(IntPtr.Zero, status.error_buf.data);
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    private sealed class DeclaredErrorConverter : FfiConverterRustBuffer<InvalidOperationException>, CallStatusErrorHandler<InvalidOperationException>
    {
        public int Releases;
        public override void Free(RustBuffer buffer) => Releases++;
        public override InvalidOperationException Read(ref BigEndianStream stream) => new("declared");
        public override RustBuffer Alloc(int size) => throw new NotSupportedException();
        public override int AllocationSize(InvalidOperationException value) => throw new NotSupportedException();
        public override void Write(InvalidOperationException value, ref BigEndianStream stream) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeclaredErrorConverterOwnsTheBufferEvenOnDecodeFailure(bool malformed)
    {
        var converter = new DeclaredErrorConverter();
        int fallbackReleases = 0;
        var status = new UniffiRustCallStatus { code = 1, error_buf = new RustBuffer { len = malformed ? 1UL : 0UL } };
        Exception? error = Record.Exception(() => UniffiHelpers.ThrowCallStatus(ref status, converter, _ => fallbackReleases++));
        if (malformed) Assert.IsType<ArgumentException>(error);
        else Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, converter.Releases);
        Assert.Equal(0, fallbackReleases);
    }

    [Fact]
    public void TestRustBufferLengthExceedsCapacityThrows()
    {
        var buf = new RustBuffer
        {
            capacity = 10,
            len = 20,
            data = new IntPtr(12345)
        };

        var ex = Assert.Throws<ArgumentException>(() => buf.AsStream());
        Assert.Contains("cannot exceed capacity", ex.Message);
    }

    [Fact]
    public void TestRustBufferNullDataWithNonZeroLengthThrows()
    {
        var buf = new RustBuffer
        {
            capacity = 10,
            len = 5,
            data = IntPtr.Zero
        };

        var ex = Assert.Throws<ArgumentException>(() => buf.AsStream());
        Assert.Contains("cannot be null", ex.Message);
    }

    [Fact]
    public void TestRustBufferZeroLengthWithNullDataSucceeds()
    {
        var buf = new RustBuffer
        {
            capacity = 0,
            len = 0,
            data = IntPtr.Zero
        };

        var stream = buf.AsStream();
        Assert.Equal(0, stream.Length);
        Assert.False(stream.HasRemaining());
    }

    [Fact]
    public void TestRustBufferWritableNullDataWithNonZeroCapacityThrows()
    {
        var buf = new RustBuffer
        {
            capacity = 10,
            len = 0,
            data = IntPtr.Zero
        };

        var ex = Assert.Throws<ArgumentException>(() => buf.AsWriteableStream());
        Assert.Contains("cannot be null", ex.Message);
    }

    [Fact]
    public void TestBigEndianStreamNegativeCheckRemainingThrows()
    {
        byte[] buffer = new byte[] { 1, 2, 3 };
        unsafe
        {
            fixed (byte* p = buffer)
            {
                var stream = new BigEndianStream(p, buffer.Length);
                bool threw = false;
                try { stream.CheckRemaining(-1); }
                catch (ArgumentOutOfRangeException) { threw = true; }
                Assert.True(threw);
            }
        }
    }

    [Fact]
    public void TestBigEndianStreamNegativeReadBytesThrows()
    {
        byte[] buffer = new byte[] { 1, 2, 3 };
        unsafe
        {
            fixed (byte* p = buffer)
            {
                var stream = new BigEndianStream(p, buffer.Length);
                bool threw = false;
                try { stream.ReadBytes(-5); }
                catch (ArgumentOutOfRangeException) { threw = true; }
                Assert.True(threw);
            }
        }
    }

    [Fact]
    public void TestBigEndianStreamNegativeStringLengthThrows()
    {
        // Encoded Int32 length = -1 (0xFF, 0xFF, 0xFF, 0xFF) followed by dummy payload
        byte[] payload = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0x41, 0x42 };
        unsafe
        {
            fixed (byte* p = payload)
            {
                var stream = new BigEndianStream(p, payload.Length);
                bool threw = false;
                try { stream.ReadString(); }
                catch (StreamUnderflowException) { threw = true; }
                Assert.True(threw);
            }
        }
    }

    [Fact]
    public void TestBigEndianStream_BatchInt32List_RoundtripsCorrectly()
    {
        var input = new System.Collections.Generic.List<int> { 0, 1, -1, int.MaxValue, int.MinValue, 42, 1337 };
        byte[] buffer = new byte[4 + input.Count * sizeof(int)];
        unsafe
        {
            fixed (byte* p = buffer)
            {
                var writeStream = new BigEndianStream(p, buffer.Length);
                writeStream.WriteInt32List(input);
                Assert.Equal(buffer.Length, writeStream.Position);

                var readStream = new BigEndianStream(p, buffer.Length);
                var output = readStream.ReadInt32List();
                Assert.Equal(input, output);
            }
        }
    }

    [Fact]
    public void TestBigEndianStream_BatchDoubleList_RoundtripsCorrectly()
    {
        var input = new System.Collections.Generic.List<double> { 0.0, 3.1415926535, -2.71828, double.MaxValue, double.MinValue };
        byte[] buffer = new byte[4 + input.Count * sizeof(double)];
        unsafe
        {
            fixed (byte* p = buffer)
            {
                var writeStream = new BigEndianStream(p, buffer.Length);
                writeStream.WriteFloat64List(input);
                Assert.Equal(buffer.Length, writeStream.Position);

                var readStream = new BigEndianStream(p, buffer.Length);
                var output = readStream.ReadFloat64List();
                Assert.Equal(input, output);
            }
        }
    }

    [Fact]
    public void TestBigEndianStream_CorruptCountExceedingRemaining_ThrowsUniffiException()
    {
        byte[] payload = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(payload.AsSpan(0, 4), 1_000_000);
        unsafe
        {
            fixed (byte* p = payload)
            {
                var stream = new BigEndianStream(p, payload.Length);
                bool threw = false;
                try
                {
                    stream.ReadInt32List();
                }
                catch (UniffiException ex)
                {
                    threw = true;
                    Assert.Contains("exceeds remaining buffer bytes", ex.Message);
                }
                Assert.True(threw);
            }
        }
    }
}
