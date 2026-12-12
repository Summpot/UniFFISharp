using System;
using System.IO;
using UniFFISharp.Generator.PeParser;
using Xunit;
using static UniFFISharp.Tests.NativeObjectFixture;

namespace UniFFISharp.Tests;

public class MetadataCacheTests
{
    private static byte[] RecordArchive(string name) =>
        Archive(("record.obj", Coff(UniRecord(name), "UNIFFI_META_RECORD")));

    private static string Record(string path) =>
        Assert.Single(Assert.Single(PeMetadataExtractor.ExtractAll(path)).Records).Name;

    [Fact]
    public void AChangeInTheSelectedFallbackInvalidatesAnEmptyPreferredArchive()
    {
        using var library = new BoltTestLibrary(RecordArchive("Original"));
        string path = library.LibraryPath;
        string lib = Path.ChangeExtension(path, ".lib");
        string alternate = Path.ChangeExtension(path, ".a");
        File.WriteAllBytes(lib, Archive());
        Assert.Equal(lib, PeMetadataExtractor.ResolveTargetFilePath(path));
        Assert.Equal("Original", Record(path));

        File.WriteAllBytes(path, RecordArchive("UpdatedInput"));
        Assert.Equal("UpdatedInput", Record(path));
        File.WriteAllBytes(alternate, RecordArchive("Alternate"));
        Assert.Equal("Alternate", Record(path));
        File.WriteAllBytes(alternate, RecordArchive("NewAlternate"));
        Assert.Equal("NewAlternate", Record(path));
        File.WriteAllBytes(lib, RecordArchive("Preferred"));
        Assert.Equal("Preferred", Record(path));
        Assert.Equal("NewAlternate", Record(alternate));
    }

    [Fact]
    public void ReplacingASidecarWithTheSameSizeAndTimestampDoesNotReuseAnotherPath()
    {
        using var library = new BoltTestLibrary(RecordArchive("Base"));
        string lib = Path.ChangeExtension(library.LibraryPath, ".lib");
        string alternate = Path.ChangeExtension(library.LibraryPath, ".a");
        File.WriteAllBytes(lib, RecordArchive("Left"));
        File.WriteAllBytes(alternate, RecordArchive("Next"));
        File.SetLastWriteTimeUtc(alternate, File.GetLastWriteTimeUtc(lib));
        Assert.Equal("Left", Record(library.LibraryPath));
        File.Delete(lib);
        Assert.Equal("Next", Record(library.LibraryPath));
    }

    [Fact]
    public void EnginesCacheTheirOwnSourcesAndHonorCallerProvidedBytes()
    {
        const string frame = """{"magic":"boltffi.bindings"}""";
        using var library = new BoltTestLibrary(RecordArchive("File"));
        string path = library.LibraryPath;
        var fi = new FileInfo(path);
        long ticks = fi.LastWriteTimeUtc.Ticks;
        Assert.False(PeMetadataExtractor.IsCached(path, ticks, fi.Length));
        var uni = PeMetadataExtractor.ExtractAll(path, RecordArchive("Bytes"));
        Assert.Equal("Bytes", Record(path));
        Assert.Same(uni, PeMetadataExtractor.ExtractAll(path));
        Assert.True(PeMetadataExtractor.IsCached(path, ticks, fi.Length));
        Assert.False(BoltFfiMetadataExtractor.IsCached(path, ticks, fi.Length));
        var bolt = BoltFfiMetadataExtractor.ExtractAll(path, BoltTestLibrary.Frame(frame));
        Assert.Equal(frame, Assert.Single(bolt).RawJson);
        Assert.Same(bolt, BoltFfiMetadataExtractor.ExtractAll(path));
        Assert.True(BoltFfiMetadataExtractor.IsCached(path, ticks, fi.Length));
        Assert.False(BoltFfiMetadataExtractor.IsCached(path, ticks + 1, fi.Length));
        Assert.False(PeMetadataExtractor.IsCached(path, ticks, fi.Length + 1));

        string archive = Path.ChangeExtension(path, ".a");
        File.WriteAllBytes(archive, RecordArchive("Sidecar"));
        Assert.Equal("Sidecar", Record(path));
        Assert.Same(bolt, BoltFfiMetadataExtractor.ExtractAll(path));
        Assert.Equal("Sidecar", Assert.Single(Assert.Single(PeMetadataExtractor.ExtractAll(path, RecordArchive("Ignored"))).Records).Name);
        File.Delete(path);
        Assert.Empty(PeMetadataExtractor.ExtractAll(path));
        Assert.Empty(BoltFfiMetadataExtractor.ExtractAll(path));
    }
}
