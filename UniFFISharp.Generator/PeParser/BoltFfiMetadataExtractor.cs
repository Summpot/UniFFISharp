using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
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

        byte[]? section = BoltFfiSections.Find(new ObjectImage(fileBytes), fileBytes);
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

    private static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractArchive(Stream stream)
    {
        var envelopes = new List<BoltFfiMetadataEnvelope>();
        var archive = new ArchiveReader(stream);
        byte[] header = new byte[64];
        foreach (var member in archive.Objects())
        {
            if (member.Size < 20) continue;
            stream.Position = member.Offset;
            if (!ArchiveReader.ReadExactly(stream, header, Math.Min(header.Length, member.Size))) continue;
            var section = BoltFfiSections.Find(new ObjectImage(stream, member.Offset, member.Size), header);
            if (section != null) envelopes.AddRange(DecodeSectionBytes(section));
        }
        return envelopes;
    }
}
