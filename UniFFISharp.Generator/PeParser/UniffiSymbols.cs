namespace UniFFISharp.Generator.PeParser;

internal static class UniffiSymbols
{
    internal static bool HasPrefix(byte[] data, int offset, int length)
    {
        if (length < 11 || offset < 0 || offset > data.Length - 11) return false;
        return (data[offset + 0] | 0x20) == 'u' &&
               (data[offset + 1] | 0x20) == 'n' &&
               (data[offset + 2] | 0x20) == 'i' &&
               (data[offset + 3] | 0x20) == 'f' &&
               (data[offset + 4] | 0x20) == 'f' &&
               (data[offset + 5] | 0x20) == 'i' &&
               data[offset + 6] == (byte)'_' &&
               (data[offset + 7] | 0x20) == 'm' &&
               (data[offset + 8] | 0x20) == 'e' &&
               (data[offset + 9] | 0x20) == 't' &&
               (data[offset + 10] | 0x20) == 'a';
    }
}
