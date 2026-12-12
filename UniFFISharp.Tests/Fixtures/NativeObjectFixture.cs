using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace UniFFISharp.Tests;

internal static class NativeObjectFixture
{
    internal static byte[] Archive(params (string Name, byte[] Data)[] members)
    {
        using var buffer = new MemoryStream();
        buffer.Write("!<arch>\n"u8);
        foreach (var (name, data) in members)
        {
            buffer.Write(Encoding.ASCII.GetBytes($"{name,-16}{0,-12}{0,-6}{0,-6}{0,-8}{data.Length,-10}\x60\n"));
            buffer.Write(data);
            if (data.Length % 2 != 0) buffer.WriteByte(10);
        }
        return buffer.ToArray();
    }

    internal static byte[] UniRecord(string name) =>
        [2, 4, .. "demo"u8, checked((byte)name.Length), .. Encoding.ASCII.GetBytes(name), 0, 0, 0, 0];

    internal static byte[] Coff(byte[] data, string? symbol = null)
    {
        const int dataOffset = 20 + 40; // file header and one section header
        int symbolOffset = dataOffset + data.Length;
        byte[] coff = new byte[symbolOffset + (symbol == null ? 0 : 18 + 4 + symbol.Length + 1)];
        BinaryPrimitives.WriteUInt16LittleEndian(coff.AsSpan(2), 1);
        ".boltffi"u8.CopyTo(coff.AsSpan(20));
        BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(36), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(40), dataOffset);
        data.CopyTo(coff, dataOffset);

        if (symbol != null)
        {
            ".rodata\0"u8.CopyTo(coff.AsSpan(20));
            BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(8), (uint)symbolOffset);
            BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(12), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(symbolOffset + 4), 4);
            BinaryPrimitives.WriteUInt16LittleEndian(coff.AsSpan(symbolOffset + 12), 1);
            BinaryPrimitives.WriteUInt32LittleEndian(coff.AsSpan(symbolOffset + 18), (uint)symbol.Length + 5);
            Encoding.ASCII.GetBytes(symbol, coff.AsSpan(symbolOffset + 22));
        }
        return coff;
    }
}
