using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.PeParser;

/// <summary>
/// Extracts UniFFI metadata from static library archives (.lib on Windows / .a on Unix).
/// Supports both COFF archives (MSVC / Windows) and ELF object members (Unix / Linux).
/// </summary>
public static class ArchiveMetadataExtractor
{
    private static readonly byte[] ArchiveMagic = Encoding.ASCII.GetBytes("!<arch>\n");

    /// <summary>
    /// Maximum allowed symbols or members in an archive linker member to prevent excessive memory allocation.
    /// Default is 1,000,000.
    /// </summary>
    public static int MaxArchiveSymbols { get; set; } = 1_000_000;

    public static bool IsArchive(byte[] data)
    {
        if (data == null || data.Length < 8) return false;
        for (int i = 0; i < 8; i++)
        {
            if (data[i] != ArchiveMagic[i]) return false;
        }
        return true;
    }

    public static bool IsArchive(Stream stream)
    {
        if (stream == null || stream.Length < 8) return false;
        long origPos = stream.Position;
        byte[] magic = new byte[8];
        try
        {
            return ArchiveReader.ReadExactly(stream, magic, magic.Length) && IsArchive(magic);
        }
        finally
        {
            stream.Position = origPos;
        }
    }

    public static ComponentInterface? Extract(string filePath)
    {
        var all = ExtractAll(filePath);
        return all.Count > 0 ? all[0] : null;
    }

    public static ComponentInterface? Extract(byte[] fileBytes)
    {
        var all = ExtractAll(fileBytes);
        return all.Count > 0 ? all[0] : null;
    }

    public static ComponentInterface? Extract(Stream stream)
    {
        var all = ExtractAll(stream);
        return all.Count > 0 ? all[0] : null;
    }

    public static IReadOnlyList<ComponentInterface> ExtractAll(string filePath)
    {
        if (!File.Exists(filePath)) return Array.Empty<ComponentInterface>();
        using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        return ExtractAll(stream);
    }

    public static IReadOnlyList<ComponentInterface> ExtractAll(byte[] fileBytes)
    {
        if (fileBytes == null || fileBytes.Length < 8) return Array.Empty<ComponentInterface>();
        using var ms = new MemoryStream(fileBytes, false);
        return ExtractAll(ms);
    }

    public static IReadOnlyList<ComponentInterface> ExtractAll(Stream stream)
    {
        if (!IsArchive(stream))
        {
            return Array.Empty<ComponentInterface>();
        }

        var exports = new UniffiSymbols();
        var archive = new ArchiveReader(stream);
        HashSet<long> selected;
        try
        {
            selected = ArchiveIndex.FindMetadata(archive, MaxArchiveSymbols);
        }
        catch
        {
            return Array.Empty<ComponentInterface>();
        }

        foreach (var member in archive.Objects(selected))
        {
            if (member.Size < 20) continue;
            byte[]? objBytes = member.ReadBytes();
            if (objBytes == null) continue;

            List<(string, ArraySegment<byte>)> extractedSymbols;
            try
            {
                extractedSymbols = ExtractFromObject(objBytes);
            }
            catch
            {
                continue;
            }

            exports.AddRange(extractedSymbols);
        }

        return exports.Metadata.BuildAll();
    }

    internal static List<(string Name, ArraySegment<byte> Data)> ExtractFromObject(byte[] objBytes)
    {
        if (ElfMetadataExtractor.IsElf(objBytes))
            return ElfMetadataExtractor.ExtractSymbols(objBytes, archive: true);

        var results = new List<(string, ArraySegment<byte>)>();
        // Check if Mach-O object file
        if (MachOMetadataExtractor.IsMachO(objBytes))
        {
            ExtractFromMachO(objBytes, results);
            return results;
        }

        // COFF object file
        ExtractFromCoff(objBytes, results);
        return results;
    }

    private static void ExtractFromMachO(byte[] objBytes, List<(string, ArraySegment<byte>)> results)
    {
        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(objBytes.AsSpan(0, 4));
        bool isLE = (magic == 0xFEEDFACF || magic == 0xFEEDFACE);
        results.AddRange(MachOMetadataExtractor.ExtractSymbolsMachO64(objBytes, isLE));
    }

    private static void ExtractFromCoff(byte[] objBytes, List<(string, ArraySegment<byte>)> results)
    {
        if (objBytes.Length < 20) return;

        ushort numSections = BitConverter.ToUInt16(objBytes, 2);
        uint symTableOffset = BitConverter.ToUInt32(objBytes, 8);
        uint numSyms = BitConverter.ToUInt32(objBytes, 12);
        ushort optHeaderSize = BitConverter.ToUInt16(objBytes, 16);

        long secHeadersStartLong = 20L + (long)optHeaderSize;
        if (secHeadersStartLong + (long)numSections * 40L > objBytes.Length) return;
        int secHeadersStart = (int)secHeadersStartLong;

        var secHeaders = new (string name, uint rawDataPtr, uint rawDataSize)[numSections];
        for (int i = 0; i < numSections; i++)
        {
            int secOffset = secHeadersStart + i * 40;
            string secName = Encoding.ASCII.GetString(objBytes, secOffset, 8).TrimEnd('\0');
            uint rawDataSize = BitConverter.ToUInt32(objBytes, secOffset + 16);
            uint rawDataPtr = BitConverter.ToUInt32(objBytes, secOffset + 20);
            secHeaders[i] = (secName, rawDataPtr, rawDataSize);
        }

        long symTableEnd = (long)symTableOffset + (long)numSyms * 18L;
        if (symTableEnd > objBytes.Length || numSyms > (uint)MaxArchiveSymbols) return;

        long strTableOffsetLong = symTableEnd;

        for (int i = 0; i < numSyms; i++)
        {
            long entryOffsetLong = (long)symTableOffset + (long)i * 18L;
            if (entryOffsetLong + 18 > objBytes.Length) break;
            int entryOffset = (int)entryOffsetLong;

            byte numAux = objBytes[entryOffset + 17];
            i += numAux; // skip aux entries

            uint nameZero = BitConverter.ToUInt32(objBytes, entryOffset);
            if (nameZero != 0)
            {
                // Short COFF symbol name is at most 8 bytes, so it cannot start with "UNIFFI_META" (11 chars).
                continue;
            }

            uint strOffset = BitConverter.ToUInt32(objBytes, entryOffset + 4);
            long fullStrOffset = strTableOffsetLong + (long)strOffset;
            if (fullStrOffset < 0 || fullStrOffset >= objBytes.Length) continue;

            int strStart = (int)fullStrOffset;
            int nullPos = Array.IndexOf<byte>(objBytes, 0, strStart);
            if (nullPos < 0) nullPos = objBytes.Length;
            int strLen = nullPos - strStart;
            if (!UniffiSymbols.HasPrefix(objBytes, strStart, strLen)) continue;

            string symName = Encoding.ASCII.GetString(objBytes, strStart, strLen);
            uint symValue = BitConverter.ToUInt32(objBytes, entryOffset + 8);
            short secNum = BitConverter.ToInt16(objBytes, entryOffset + 12);

            {
                if (secNum > 0 && secNum <= secHeaders.Length)
                {
                    var sec = secHeaders[secNum - 1];
                    long dataStart = (long)sec.rawDataPtr + (long)symValue;
                    if (dataStart < objBytes.Length && symValue <= sec.rawDataSize)
                    {
                        long availLong = Math.Min((long)sec.rawDataSize - (long)symValue, (long)objBytes.Length - dataStart);
                        if (availLong > 0)
                        {
                            results.Add((symName, new ArraySegment<byte>(objBytes, (int)dataStart, (int)availLong)));
                        }
                    }
                }
            }
        }
    }
}
