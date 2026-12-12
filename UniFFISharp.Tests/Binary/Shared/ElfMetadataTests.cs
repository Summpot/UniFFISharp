using System;
using System.Buffers.Binary;
using UniFFISharp.Generator.PeParser;
using Xunit;
using static UniFFISharp.Tests.NativeObjectFixture;

namespace UniFFISharp.Tests;

public class ElfMetadataTests
{
    // One string table, one symbol and a payload. Offsets are deliberately
    // different from virtual addresses for the dynamic library case.
    private static byte[] Elf(bool wide, bool little, bool dynamic, byte[] payload, bool implicitSize = false)
    {
        int header = wide ? 64 : 52;
        int section = wide ? 64 : 40;
        int word = wide ? 8 : 4;
        int entry = wide ? 24 : 16;
        byte[] names = "\0UNIFFI_META_RECORD\0.boltffi\0"u8.ToArray();
        int strings = header + section * 4;
        int symbols = strings + names.Length;
        int raw = symbols + entry;
        byte[] data = new byte[raw + payload.Length];
        void Put(int pos, int value, int size = 4)
        {
            for (int i = 0; i < size; i++) data[pos + (little ? i : size - i - 1)] = (byte)((long)value >> (8 * i));
        }
        void Section(int index, int type, int address, int offset, int length, int link)
        {
            int pos = header + section * index;
            Put(pos + 4, type);
            Put(pos + 8 + word, address, word);
            Put(pos + 8 + word * 2, offset, word);
            Put(pos + 8 + word * 3, length, word);
            Put(pos + 8 + word * 4, link);
        }

        "\u007fELF"u8.CopyTo(data);
        data[4] = (byte)(wide ? 2 : 1);
        data[5] = (byte)(little ? 1 : 2);
        Put(wide ? 40 : 32, header, word);
        Put(header - 6, section, 2);
        Put(header - 4, 4, 2);
        Put(header - 2, 1, 2);
        int address = dynamic ? 0x2000 : 0;
        Section(1, 3, 0, strings, names.Length, 0);
        Section(2, dynamic ? 11 : 2, 0, symbols, entry, 1);
        Section(3, 1, address, raw, payload.Length, 0);
        Put(header + 3 * section, names.Length - 9);
        names.CopyTo(data, strings);
        Put(symbols, 1);
        Put(symbols + (wide ? 6 : 14), 3, 2);
        Put(symbols + word, address, word);
        Put(symbols + word * 2, implicitSize ? 0 : payload.Length, word);
        payload.CopyTo(data, raw);
        return data;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void SharedObjectResolvesVirtualAddressesAndZeroSize(bool wide, bool little)
    {
        foreach (bool implicitSize in new[] { false, true })
        {
            byte[] bytes = Elf(wide, little, true, UniRecord("Shared"), implicitSize);
            var ci = Assert.Single(ElfMetadataExtractor.ExtractAll(bytes));
            Assert.Equal("Shared", Assert.Single(ci.Records).Name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArchiveUsesTheStaticElf64SymbolTable(bool little)
    {
        byte[] archive = Archive(
            ("shared.so", Elf(true, little, true, UniRecord("Shared"))),
            ("static.o", Elf(true, little, false, UniRecord("Static"))));
        var ci = Assert.Single(PeMetadataExtractor.ExtractAll(archive));
        Assert.Equal("Static", Assert.Single(ci.Records).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoltSectionReadsAgreeForStandaloneAndArchivedElf64(bool little)
    {
        byte[] elf = Elf(true, little, false, BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}"""));
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(elf));
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(Archive(("bolt.o", elf))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OutOfRangeSectionsAndNamesAreIgnored(bool wide)
    {
        byte[] bytes = Elf(wide, true, true, UniRecord("Bad"));
        Array.Fill(bytes, (byte)0xff, wide ? 40 : 32, wide ? 8 : 4);
        Assert.Empty(ElfMetadataExtractor.ExtractAll(bytes));

        bytes = Elf(wide, true, true, UniRecord("Bad"));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(wide ? 64 + 2 * 64 + 40 : 52 + 2 * 40 + 24), uint.MaxValue);
        Assert.Empty(ElfMetadataExtractor.ExtractAll(bytes));

        bytes = Elf(wide, true, true, UniRecord("Bad"));
        Array.Clear(bytes, wide ? 64 + 64 + 32 : 52 + 40 + 20, wide ? 8 : 4);
        Assert.Empty(ElfMetadataExtractor.ExtractAll(bytes));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(64 + 64 + 24)]
    [InlineData(64 + 3 * 64 + 24)]
    public void BoltIgnoresOverflowingTableNameAndSectionOffsets(int offset)
    {
        byte[] valid = Elf(true, true, false, BoltTestLibrary.Frame("""{"magic":"boltffi.bindings"}"""));
        byte[] invalid = (byte[])valid.Clone();
        BinaryPrimitives.WriteUInt64LittleEndian(invalid.AsSpan(offset), ulong.MaxValue);
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(invalid));
        Assert.Single(BoltFfiMetadataExtractor.ExtractAll(Archive(("bad.o", invalid), ("good.o", valid))));
    }
}
