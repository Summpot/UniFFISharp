using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AsmResolver.PE;
using AsmResolver.PE.Exports;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.PeParser;

public static class PeMetadataExtractor
{
    private static readonly MetadataCache<ComponentInterface> Cache = new(includeSidecars: true);

    public static ComponentInterface? Extract(string dllPath)
    {
        var all = ExtractAll(dllPath);
        return all.Count > 0 ? all[0] : null;
    }

    public static ComponentInterface? Extract(byte[] fileBytes)
    {
        var all = ExtractAll(fileBytes);
        return all.Count > 0 ? all[0] : null;
    }

    public static string ResolveTargetFilePath(string dllPath) =>
        LibraryFiles.Candidates(Path.GetFullPath(dllPath), includeSidecars: true).First();

    public static bool IsCached(string dllPath, long ticks, long length) => Cache.IsCached(dllPath, ticks, length);

    public static IReadOnlyList<ComponentInterface> ExtractAll(string dllPath, byte[]? fileBytes = null)
    {
        if (!File.Exists(dllPath)) return Array.Empty<ComponentInterface>();
        try
        {
            return Cache.Read(dllPath, fileBytes, ExtractFile);
        }
        catch
        {
            return ExtractFile(dllPath, fileBytes);
        }
    }

    private static IReadOnlyList<ComponentInterface> ExtractFile(string dllPath, byte[]? bytes)
    {
        if (bytes != null) return ExtractAll(bytes);
        if (!File.Exists(dllPath)) return Array.Empty<ComponentInterface>();
        if (LibraryFiles.IsArchive(dllPath)) return ArchiveMetadataExtractor.ExtractAll(dllPath);

        // Read minimal header to determine format
        byte[] header = new byte[64];
        using (var fs = new FileStream(dllPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            ArchiveReader.ReadExactly(fs, header, header.Length);
        }

        if (ArchiveMetadataExtractor.IsArchive(header))
        {
            return ArchiveMetadataExtractor.ExtractAll(dllPath);
        }

        if (ElfMetadataExtractor.IsElf(header))
        {
            return ElfMetadataExtractor.ExtractAll(dllPath);
        }

        if (MachOMetadataExtractor.IsMachO(header))
        {
            return MachOMetadataExtractor.ExtractAll(dllPath);
        }

        // PE format (.dll, .exe) parsed via AsmResolver from file
        try
        {
            var peImage = PEImage.FromFile(dllPath);
            return ExtractFromPeImage(peImage);
        }
        catch
        {
            // If File-based PE read fails or file is not standard PE, fallback to Extract(byte[]) if file size is small (< 100MB)
            var fileInfo = new FileInfo(dllPath);
            if (fileInfo.Length < 100 * 1024 * 1024)
            {
                try
                {
                    byte[] fileBytes = File.ReadAllBytes(dllPath);
                    return ExtractAll(fileBytes);
                }
                catch { }
            }
            return Array.Empty<ComponentInterface>();
        }
    }

    public static IReadOnlyList<ComponentInterface> ExtractAll(byte[] fileBytes)
    {
        if (ArchiveMetadataExtractor.IsArchive(fileBytes))
        {
            return ArchiveMetadataExtractor.ExtractAll(fileBytes);
        }

        if (ElfMetadataExtractor.IsElf(fileBytes))
        {
            return ElfMetadataExtractor.ExtractAll(fileBytes);
        }

        if (MachOMetadataExtractor.IsMachO(fileBytes))
        {
            return MachOMetadataExtractor.ExtractAll(fileBytes);
        }

        // PE format (.dll, .exe) parsed via AsmResolver
        PEImage peImage;
        try
        {
            peImage = PEImage.FromBytes(fileBytes);
        }
        catch
        {
            return Array.Empty<ComponentInterface>();
        }

        return ExtractFromPeImage(peImage);
    }

    private static IReadOnlyList<ComponentInterface> ExtractFromPeImage(PEImage peImage)
    {
        if (peImage.Exports == null || peImage.Exports.Entries.Count == 0)
        {
            return Array.Empty<ComponentInterface>();
        }

        var exports = new UniffiSymbols();

        foreach (var export in peImage.Exports.Entries)
        {
            string? rawName = export.Name;
            if (string.IsNullOrEmpty(rawName)) continue;
            string name = rawName!;

            // Handle Darwin/macOS style leading underscore if present
            if (name.StartsWith("_"))
            {
                name = name.Substring(1);
            }

            if (!exports.Register(name)) continue;

            try
            {
                if (export.Address == null || !export.Address.CanRead)
                {
                    exports.Metadata.DiscoveredSymbols.Add($"{name} (cannot read address)");
                    continue;
                }

                var reader = export.Address.CreateReader();
                uint maxProbe = Math.Min(reader.RemainingLength, 512u);
                byte[] data = reader.ReadBytes((int)maxProbe);

                if (data.Length == 0)
                {
                    exports.Metadata.DiscoveredSymbols.Add($"{name} (len=0)");
                    continue;
                }

                object? item;
                try
                {
                    var metadataReader = new MetadataReader(data);
                    item = metadataReader.ReadItem();
                }
                catch (Exception ex) when (maxProbe < reader.RemainingLength + maxProbe &&
                                           (ex is InvalidOperationException || ex is ArgumentException))
                {
                    var fullReader = export.Address.CreateReader();
                    data = fullReader.ReadToEnd();
                    var metadataReader = new MetadataReader(data);
                    item = metadataReader.ReadItem();
                }

                if (item == null)
                {
                    exports.Metadata.DiscoveredSymbols.Add($"{name} (item is null, code={data[0]})");
                    continue;
                }
                exports.Metadata.DiscoveredSymbols.Add($"{name} (parsed {item.GetType().Name})");

                exports.Metadata.AddItem(item);
            }
            catch (Exception ex)
            {
                exports.Metadata.DiscoveredSymbols.Add($"{name} (read/parse ex: {ex.Message})");
            }
        }

        return exports.Metadata.BuildAll();
    }
}
