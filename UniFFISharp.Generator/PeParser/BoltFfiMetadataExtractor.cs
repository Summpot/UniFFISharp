using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AsmResolver.PE.File;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.PeParser;

/// <summary>
/// Extracts and parses BoltFFI binding metadata embedded in compiled binaries.
/// Reads .boltffi (PE / ELF / COFF) or __DATA,__boltffi (Mach-O) linker sections,
/// validates the BFFIMD01 frame header, and deserializes JSON envelopes.
/// </summary>
public static class BoltFfiMetadataExtractor
{
    private static readonly byte[] RecordMagic = Encoding.ASCII.GetBytes("BFFIMD01");
    private static readonly ConcurrentDictionary<string, (long Ticks, long Length, IReadOnlyList<BoltFfiMetadataEnvelope> Envelopes)> s_cache =
        new(StringComparer.OrdinalIgnoreCase);

    public static bool IsCached(string filePath, long ticks, long length)
    {
        try
        {
            string fullPath = Path.GetFullPath(filePath);
            return s_cache.TryGetValue(fullPath, out var cached) && cached.Ticks == ticks && cached.Length == length;
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractAll(string filePath, byte[]? fileBytes = null)
    {
        if (!File.Exists(filePath)) return Array.Empty<BoltFfiMetadataEnvelope>();

        try
        {
            string fullPath = Path.GetFullPath(filePath);
            var fi = new FileInfo(fullPath);
            long ticks = fi.LastWriteTimeUtc.Ticks;
            long len = fi.Length;

            if (s_cache.TryGetValue(fullPath, out var cached) && cached.Ticks == ticks && cached.Length == len)
            {
                return cached.Envelopes;
            }

            var results = fileBytes != null ? ExtractAll(fileBytes) : ExtractAllInternal(fullPath);
            s_cache[fullPath] = (ticks, len, results);
            return results;
        }
        catch
        {
            return Array.Empty<BoltFfiMetadataEnvelope>();
        }
    }

    private static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractAllInternal(string filePath)
    {
        if (!File.Exists(filePath)) return Array.Empty<BoltFfiMetadataEnvelope>();

        try
        {
            if (filePath.EndsWith(".lib", StringComparison.OrdinalIgnoreCase) ||
                filePath.EndsWith(".a", StringComparison.OrdinalIgnoreCase))
            {
                using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (ArchiveMetadataExtractor.IsArchive(fs))
                {
                    return ExtractArchive(fs);
                }
            }

            byte[] fileBytes = File.ReadAllBytes(filePath);
            return ExtractAll(fileBytes);
        }
        catch
        {
            return Array.Empty<BoltFfiMetadataEnvelope>();
        }
    }

    /// <summary>
    /// Extracts all BoltFFI metadata envelopes from memory bytes of a library or archive.
    /// </summary>
    public static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractAll(byte[] fileBytes)
    {
        if (fileBytes == null || fileBytes.Length < BoltFfiSections.RecordHeaderSize)
        {
            return Array.Empty<BoltFfiMetadataEnvelope>();
        }

        if (ArchiveMetadataExtractor.IsArchive(fileBytes))
        {
            using var stream = new MemoryStream(fileBytes, false);
            return ExtractArchive(stream);
        }

        if (fileBytes.AsSpan().StartsWith(RecordMagic)) return DecodeSectionBytes(fileBytes);

        byte[]? section = ExtractSectionFromAny(fileBytes);
        return section != null ? DecodeSectionBytes(section) : Array.Empty<BoltFfiMetadataEnvelope>();
    }

    /// <summary>
    /// Decodes all self-delimiting BFFIMD01 records from the raw bytes of a .boltffi section.
    /// </summary>
    public static List<BoltFfiMetadataEnvelope> DecodeSectionBytes(byte[] sectionBytes)
    {
        var envelopes = new List<BoltFfiMetadataEnvelope>();
        if (sectionBytes == null || sectionBytes.Length < BoltFfiSections.RecordHeaderSize) return envelopes;

        int offset = 0;
        while (offset <= sectionBytes.Length - BoltFfiSections.RecordHeaderSize)
        {
            if (!sectionBytes.AsSpan(offset).StartsWith(RecordMagic))
            {
                // Advance 1 byte and scan ahead in case of alignment padding
                offset++;
                continue;
            }

            ulong payloadLen = BinaryPrimitives.ReadUInt64LittleEndian(sectionBytes.AsSpan(offset + 8, 8));
            int payloadStart = offset + BoltFfiSections.RecordHeaderSize;
            if (payloadLen == 0 || payloadLen > (ulong)(sectionBytes.Length - payloadStart))
            {
                break;
            }

            try
            {
                string json = Encoding.UTF8.GetString(sectionBytes, payloadStart, (int)payloadLen);
                var envelope = BoltFfiMetadataEnvelope.Parse(json);
                if (envelope != null && envelope.IsValid)
                {
                    envelopes.Add(envelope);
                }
            }
            catch
            {
                // Ignore parse errors on individual record
            }

            offset = payloadStart + (int)payloadLen;
        }

        return envelopes;
    }

    private static byte[]? ExtractSectionFromAny(byte[] data)
    {
        if (data == null || data.Length < 16) return null;

        // ELF (0x7F 'E' 'L' 'F')
        if (ElfMetadataExtractor.IsElf(data))
        {
            return BoltFfiSections.Elf(new ObjectImage(data), data);
        }

        // Mach-O
        if (MachOMetadataExtractor.IsMachO(data))
        {
            return ExtractSectionFromMachO(data);
        }

        // PE / COFF
        return ExtractSectionFromPeOrCoff(data);
    }

    private static byte[]? ExtractSectionFromPeOrCoff(byte[] data)
    {
        if (data.Length >= 20 && !(data[0] == (byte)'M' && data[1] == (byte)'Z'))
        {
            return BoltFfiSections.Coff(new ObjectImage(data), data);
        }

        try
        {
            using var ms = new MemoryStream(data, false);
            var peFile = PEFile.FromStream(ms);
            foreach (var section in peFile.Sections)
            {
                string name = section.Name?.ToString().TrimEnd('\0') ?? string.Empty;
                if (name.Equals(".boltffi", StringComparison.OrdinalIgnoreCase))
                {
                    if (section.Contents is AsmResolver.IReadableSegment readable)
                    {
                        var reader = readable.CreateReader(readable.Offset, readable.GetPhysicalSize());
                        return reader.ReadBytes((int)reader.Length);
                    }
                }
            }
        }
        catch
        {
            // Fallback: raw COFF object section parsing
            return BoltFfiSections.Coff(new ObjectImage(data), data);
        }

        return null;
    }

    private static byte[]? ExtractSectionFromMachO(byte[] data)
    {
        if (data.Length < 32) return null;
        uint magicBE = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(0, 4));
        byte[] machOData = data;
        if (magicBE == 0xCAFEBABE || magicBE == 0xBEBAFECA)
        {
            machOData = ExtractFromFatBinary(data);
        }

        uint magic = BinaryPrimitives.ReadUInt32LittleEndian(machOData.AsSpan(0, 4));
        bool isLE = (magic == 0xFEEDFACF || magic == 0xFEEDFACE);
        uint ncmds = ReadUInt32(machOData, 16, isLE);
        int cmdOffset = 32;

        for (int i = 0; i < ncmds && cmdOffset + 8 <= machOData.Length; i++)
        {
            uint cmd = ReadUInt32(machOData, cmdOffset, isLE);
            uint cmdsize = ReadUInt32(machOData, cmdOffset + 4, isLE);
            if (cmdsize < 8 || cmdOffset + (int)cmdsize > machOData.Length) break;

            if (cmd == 0x19 /* LC_SEGMENT_64 */ && cmdOffset + 72 <= machOData.Length)
            {
                string segName = Encoding.ASCII.GetString(machOData, cmdOffset + 8, 16).TrimEnd('\0');
                uint nsects = ReadUInt32(machOData, cmdOffset + 64, isLE);
                int secStart = cmdOffset + 72;

                for (int s = 0; s < nsects && secStart + 80 <= machOData.Length; s++)
                {
                    string sectName = Encoding.ASCII.GetString(machOData, secStart, 16).TrimEnd('\0');
                    uint offset = ReadUInt32(machOData, secStart + 48, isLE);
                    ulong size = ReadUInt64(machOData, secStart + 40, isLE);

                    if (sectName.Equals("__boltffi", StringComparison.OrdinalIgnoreCase) &&
                        (string.IsNullOrEmpty(segName) || segName.Equals("__DATA", StringComparison.OrdinalIgnoreCase)))
                    {
                        if (offset + size <= (ulong)machOData.Length && size > 0)
                        {
                            byte[] result = new byte[size];
                            Array.Copy(machOData, (int)offset, result, 0, (int)size);
                            return result;
                        }
                    }

                    secStart += 80;
                }
            }

            cmdOffset += (int)cmdsize;
        }

        return null;
    }

    private static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractArchive(Stream stream)
    {
        var envelopes = new List<BoltFfiMetadataEnvelope>();
        var archive = new ArchiveReader(stream);
        byte[] header = new byte[64];
        foreach (var member in archive.Objects())
        {
            if (member.Size < 20) continue;
            var section = TryExtractSectionStreaming(stream, member.Offset, member.Size, header);
            if (section != null) envelopes.AddRange(DecodeSectionBytes(section));
        }
        return envelopes;
    }

    private static byte[]? TryExtractSectionStreaming(Stream stream, long objStart, int memberSize, byte[] prefix)
    {
        int prefixLen = Math.Min(64, memberSize);
        stream.Position = objStart;
        if (!ArchiveReader.ReadExactly(stream, prefix, prefixLen)) return null;

        var image = new ObjectImage(stream, objStart, memberSize);
        if (ElfMetadataExtractor.IsElf(prefix))
            return prefixLen >= 64 ? BoltFfiSections.Elf(image, prefix) : null;

        // Mach-O 64-bit fast path
        if (prefixLen >= 32)
        {
            uint magicLE = BinaryPrimitives.ReadUInt32LittleEndian(prefix.AsSpan(0, 4));
            if (magicLE == 0xFEEDFACF || magicLE == 0xCFFAEDFE)
            {
                bool isLE = magicLE == 0xFEEDFACF;
                return ExtractBoltFfiSectionFromMachO64Stream(stream, objStart, memberSize, prefix, isLE);
            }
            uint magicBE = BinaryPrimitives.ReadUInt32BigEndian(prefix.AsSpan(0, 4));
            if (magicBE == 0xCAFEBABE || magicBE == 0xBEBAFECA || magicLE == 0xFEEDFACE || magicLE == 0xCEFAEDFE)
            {
                return ReadMemberAndExtract(stream, objStart, memberSize);
            }
        }

        // COFF object fast path (no "MZ" PE signature)
        if (!(prefix[0] == (byte)'M' && prefix[1] == (byte)'Z'))
        {
            return BoltFfiSections.Coff(image, prefix);
        }

        return ReadMemberAndExtract(stream, objStart, memberSize);
    }

    private static byte[]? ReadMemberAndExtract(Stream stream, long objStart, int memberSize)
    {
        byte[] objBytes = new byte[memberSize];
        stream.Position = objStart;
        if (!ArchiveReader.ReadExactly(stream, objBytes, memberSize)) return null;
        return ExtractSectionFromAny(objBytes);
    }

    private static byte[]? ExtractBoltFfiSectionFromMachO64Stream(Stream stream, long objStart, int memberSize, byte[] machHeader, bool isLE)
    {
        uint ncmds = ReadUInt32(machHeader, 16, isLE);
        uint sizeofcmds = ReadUInt32(machHeader, 20, isLE);
        if (ncmds == 0 || 32L + sizeofcmds > memberSize) return null;

        byte[] cmds = new byte[sizeofcmds];
        stream.Position = objStart + 32;
        if (!ArchiveReader.ReadExactly(stream, cmds, (int)sizeofcmds)) return null;

        int cmdOffset = 0;
        for (uint i = 0; i < ncmds && cmdOffset + 8 <= cmds.Length; i++)
        {
            uint cmd = ReadUInt32(cmds, cmdOffset, isLE);
            uint cmdsize = ReadUInt32(cmds, cmdOffset + 4, isLE);
            if (cmdsize < 8 || cmdOffset + (int)cmdsize > cmds.Length) break;

            if (cmd == 0x19 /* LC_SEGMENT_64 */ && cmdOffset + 72 <= cmds.Length)
            {
                string segName = Encoding.ASCII.GetString(cmds, cmdOffset + 8, 16).TrimEnd('\0');
                if (string.IsNullOrEmpty(segName) || segName.Equals("__DATA", StringComparison.OrdinalIgnoreCase))
                {
                    uint nsects = ReadUInt32(cmds, cmdOffset + 64, isLE);
                    int secStart = cmdOffset + 72;
                    for (uint s = 0; s < nsects && secStart + 80 <= cmds.Length; s++)
                    {
                        string sectName = Encoding.ASCII.GetString(cmds, secStart, 16).TrimEnd('\0');
                        if (sectName.Equals("__boltffi", StringComparison.OrdinalIgnoreCase))
                        {
                            uint offset = ReadUInt32(cmds, secStart + 48, isLE);
                            ulong size = ReadUInt64(cmds, secStart + 40, isLE);
                            if (size >= BoltFfiSections.RecordHeaderSize && offset + size <= (ulong)memberSize)
                            {
                                byte[] slice = new byte[(int)size];
                                stream.Position = objStart + offset;
                                if (!ArchiveReader.ReadExactly(stream, slice, (int)size)) return null;
                                return slice;
                            }
                        }
                        secStart += 80;
                    }
                }
            }

            cmdOffset += (int)cmdsize;
        }

        return null;
    }

    private static byte[] ExtractFromFatBinary(byte[] data)
    {
        if (data.Length < 8) return data;
        uint nfat = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4, 4));

        int bestOffset = 0;
        int bestSize = 0;

        for (int i = 0; i < nfat; i++)
        {
            int entryPos = 8 + i * 20;
            if (entryPos + 20 > data.Length) break;

            uint cpuType = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entryPos, 4));
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entryPos + 8, 4));
            uint size = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(entryPos + 12, 4));

            if (cpuType == 0x0100000C || (cpuType == 0x01000007 && bestOffset == 0))
            {
                bestOffset = (int)offset;
                bestSize = (int)size;
                if (cpuType == 0x0100000C) break;
            }
        }

        if (bestOffset > 0 && bestOffset + bestSize <= data.Length)
        {
            byte[] slice = new byte[bestSize];
            Array.Copy(data, bestOffset, slice, 0, bestSize);
            return slice;
        }

        return data;
    }

    private static uint ReadUInt32(byte[] data, int offset, bool isLE) =>
        isLE ? BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset, 4))
             : BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));

    private static ulong ReadUInt64(byte[] data, int offset, bool isLE) =>
        isLE ? BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(offset, 8))
             : BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(offset, 8));
}
