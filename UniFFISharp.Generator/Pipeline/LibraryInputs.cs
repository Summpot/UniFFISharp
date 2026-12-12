using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using UniFFISharp.Generator.PeParser;

namespace UniFFISharp.Generator;

internal static class LibraryInputs
{
    internal static IncrementalValueProvider<EquatableArray<ExtractedLibraryMetadata>> Create(
        IncrementalGeneratorInitializationContext context, IncrementalValueProvider<InteropEngine> engine)
    {
        // Stamp files are marked UniFFI=true. Content is "libraryPath|utcTicks".
        var stampProvider = context.AdditionalTextsProvider
            .Combine(context.AnalyzerConfigOptionsProvider)
            .Where(static pair =>
            {
                var (text, options) = pair;
                return options.GetOptions(text).TryGetValue("build_metadata.AdditionalFiles.UniFFI", out var marker) &&
                       string.Equals(marker, "true", StringComparison.OrdinalIgnoreCase);
            })
            .Select(static (pair, cancellationToken) => ReadStamp(pair.Left, cancellationToken));

        // Formatting, namespace and partial method changes never trigger native I/O.
        return stampProvider.Combine(engine)
            .Select(static (pair, _) => Extract(pair.Left, pair.Right))
            .WithTrackingName("UniFFI.LibraryMetadata")
            .Collect()
            .Select(static (items, _) => new EquatableArray<ExtractedLibraryMetadata>(items.ToArray()));
    }

    private static ExtractedLibraryMetadata Extract(string stamp, InteropEngine engineMode)
    {
        var libPath = LibraryPathFromStamp(stamp);
        if (libPath == null || !File.Exists(libPath))
        {
            return new ExtractedLibraryMetadata(stamp, libPath ?? string.Empty, Array.Empty<ComponentInterface>(), Array.Empty<BoltFfiMetadataEnvelope>());
        }

        bool enableUniFFI = engineMode != InteropEngine.BoltFFI;
        bool enableBoltFFI = engineMode != InteropEngine.UniFFI;

        IReadOnlyList<ComponentInterface> ciList = Array.Empty<ComponentInterface>();
        IReadOnlyList<BoltFfiMetadataEnvelope> boltEnvelopes = Array.Empty<BoltFfiMetadataEnvelope>();

        if (enableUniFFI && enableBoltFFI)
        {
            try
            {
                string fullPath = Path.GetFullPath(libPath);
                string peTarget = PeMetadataExtractor.ResolveTargetFilePath(fullPath);
                var peFi = new FileInfo(peTarget);
                bool peCached = PeMetadataExtractor.IsCached(fullPath, peFi.LastWriteTimeUtc.Ticks, peFi.Length);

                var fullFi = new FileInfo(fullPath);
                bool boltCached = BoltFfiMetadataExtractor.IsCached(fullPath, fullFi.LastWriteTimeUtc.Ticks, fullFi.Length);

                bool canShareBytes =
                    !fullPath.EndsWith(".lib", StringComparison.OrdinalIgnoreCase) &&
                    !fullPath.EndsWith(".a", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(peTarget, fullPath, StringComparison.OrdinalIgnoreCase);

                byte[]? sharedBytes = (canShareBytes && (!peCached || !boltCached)) ? File.ReadAllBytes(fullPath) : null;
                ciList = PeMetadataExtractor.ExtractAll(fullPath, sharedBytes);
                boltEnvelopes = BoltFfiMetadataExtractor.ExtractAll(fullPath, sharedBytes);
            }
            catch
            {
                ciList = PeMetadataExtractor.ExtractAll(libPath);
                boltEnvelopes = BoltFfiMetadataExtractor.ExtractAll(libPath);
            }
        }
        else if (enableUniFFI)
        {
            ciList = PeMetadataExtractor.ExtractAll(libPath);
        }
        else
        {
            boltEnvelopes = BoltFfiMetadataExtractor.ExtractAll(libPath);
        }

        return new ExtractedLibraryMetadata(
            stamp,
            libPath,
            ciList ?? Array.Empty<ComponentInterface>(),
            boltEnvelopes ?? Array.Empty<BoltFfiMetadataEnvelope>()
        );
    }

    private static string ReadStamp(AdditionalText text, CancellationToken cancellationToken)
    {
        try
        {
            return text.GetText(cancellationToken)?.ToString()?.Trim() ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string? LibraryPathFromStamp(string? stamp)
    {
        if (string.IsNullOrWhiteSpace(stamp))
            return null;

        int separator = stamp!.IndexOf('|');
        string path = (separator >= 0 ? stamp.Substring(0, separator) : stamp).Trim();
        return path.Length == 0 ? null : path;
    }
}

internal sealed class ExtractedLibraryMetadata : IEquatable<ExtractedLibraryMetadata>
{
    public string Stamp { get; }
    public string LibraryPath { get; }
    public IReadOnlyList<ComponentInterface> ComponentInterfaces { get; }
    public IReadOnlyList<BoltFfiMetadataEnvelope> BoltEnvelopes { get; }

    public ExtractedLibraryMetadata(
        string stamp,
        string libraryPath,
        IReadOnlyList<ComponentInterface> componentInterfaces,
        IReadOnlyList<BoltFfiMetadataEnvelope> boltEnvelopes)
    {
        Stamp = stamp ?? string.Empty;
        LibraryPath = libraryPath ?? string.Empty;
        ComponentInterfaces = componentInterfaces ?? Array.Empty<ComponentInterface>();
        BoltEnvelopes = boltEnvelopes ?? Array.Empty<BoltFfiMetadataEnvelope>();
    }

    public bool Equals(ExtractedLibraryMetadata? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        return string.Equals(Stamp, other.Stamp, StringComparison.Ordinal) &&
               string.Equals(LibraryPath, other.LibraryPath, StringComparison.Ordinal) &&
               ReferenceEquals(ComponentInterfaces, other.ComponentInterfaces) &&
               ReferenceEquals(BoltEnvelopes, other.BoltEnvelopes);
    }

    public override bool Equals(object? obj) => Equals(obj as ExtractedLibraryMetadata);

    public override int GetHashCode()
    {
        unchecked
        {
            int hash = StringComparer.Ordinal.GetHashCode(Stamp);
            hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(LibraryPath);
            hash = (hash * 397) ^ ComponentInterfaces.Count;
            hash = (hash * 397) ^ BoltEnvelopes.Count;
            return hash;
        }
    }
}
