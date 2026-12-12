using System;
using System.Buffers.Binary;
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
    private static readonly MetadataCache<BoltFfiMetadataEnvelope> Cache = new(includeSidecars: false);

    public static bool IsCached(string filePath, long ticks, long length) => Cache.IsCached(filePath, ticks, length);

    public static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractAll(string filePath, byte[]? fileBytes = null)
    {
        if (!File.Exists(filePath)) return Array.Empty<BoltFfiMetadataEnvelope>();
        try
        {
            return Cache.Read(filePath, fileBytes, ExtractFile);
        }
        catch
        {
            return Array.Empty<BoltFfiMetadataEnvelope>();
        }
    }

    private static IReadOnlyList<BoltFfiMetadataEnvelope> ExtractFile(string path, byte[]? bytes)
    {
        if (bytes != null) return ExtractAll(bytes);
        if (LibraryFiles.IsArchive(path))
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (ArchiveMetadataExtractor.IsArchive(fs)) return ExtractArchive(fs);
        }
        return ExtractAll(File.ReadAllBytes(path));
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
