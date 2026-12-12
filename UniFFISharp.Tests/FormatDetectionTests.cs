using System.IO;
using UniFFISharp.Generator.PeParser;
using Xunit;

namespace UniFFISharp.Tests;

public class FormatDetectionTests
{
    [Fact]
    public void PublicProbesRecognizeOnlyCompleteCaseSensitiveHeaders()
    {
        Assert.False(ArchiveMetadataExtractor.IsArchive((byte[])null!));
        Assert.False(ArchiveMetadataExtractor.IsArchive((Stream)null!));
        Assert.False(ElfMetadataExtractor.IsElf(null!));

        Assert.False(ArchiveMetadataExtractor.IsArchive("!<arch>"u8.ToArray()));
        Assert.False(ArchiveMetadataExtractor.IsArchive("!<ARCH>\n"u8.ToArray()));
        Assert.True(ArchiveMetadataExtractor.IsArchive("!<arch>\n"u8.ToArray()));
        Assert.False(ElfMetadataExtractor.IsElf("\u007fEL"u8.ToArray()));
        Assert.False(ElfMetadataExtractor.IsElf("\u007felf"u8.ToArray()));
        Assert.True(ElfMetadataExtractor.IsElf("\u007fELF"u8.ToArray()));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void ArchiveProbeReadsAtTheCurrentPositionAndRestoresIt(int offset, bool expected)
    {
        using var stream = new MemoryStream("?!<arch>\n"u8.ToArray()) { Position = offset };
        Assert.Equal(expected, ArchiveMetadataExtractor.IsArchive(stream));
        Assert.Equal(offset, stream.Position);
    }
}
