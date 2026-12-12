using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UniFFISharp.Generator.PeParser;

// ar offsets in linker tables point to the member header. Object readers need
// the payload after the header and any BSD extended filename, without padding.
internal readonly struct ArchiveMember(Stream stream, long headerOffset, string name, long offset, int size)
{
    internal long HeaderOffset { get; } = headerOffset;
    internal string Name { get; } = name;
    internal long Offset { get; } = offset;
    internal int Size { get; } = size;
    internal bool IsIndex => Name == "/" || Name == "//" || Name.StartsWith("__.SYMDEF", StringComparison.Ordinal);

    internal byte[]? ReadBytes()
    {
        stream.Position = Offset;
        byte[] bytes = new byte[Size];
        return ArchiveReader.ReadExactly(stream, bytes, Size) ? bytes : null;
    }
}

internal sealed class ArchiveReader(Stream stream)
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("!<arch>\n");
    internal static int FirstHeader => Magic.Length;
    private const int HeaderSize = 60;
    private readonly byte[] _header = new byte[HeaderSize];

    internal static bool IsArchive(ReadOnlySpan<byte> header) => header.StartsWith(Magic);

    internal static bool IsArchive(Stream stream)
    {
        if (stream == null || stream.Length < FirstHeader) return false;
        long position = stream.Position;
        var header = new byte[FirstHeader];
        try
        {
            return ReadExactly(stream, header, header.Length) && IsArchive(header);
        }
        finally
        {
            stream.Position = position;
        }
    }

    internal IEnumerable<ArchiveMember> Members()
    {
        long position = FirstHeader;
        while (TryRead(position, out var member))
        {
            yield return member;
            position = member.Offset + member.Size;
            if (position >= stream.Length) yield break;
            if ((position & 1) != 0) position++;
        }
    }

    internal IEnumerable<ArchiveMember> Objects(ISet<long>? selected = null)
    {
        if (selected != null && selected.Count > 0)
        {
            foreach (long position in selected)
                if (TryRead(position, out var member) && !member.IsIndex)
                    yield return member;
            yield break;
        }

        foreach (var member in Members())
            if (!member.IsIndex) yield return member;
    }

    private bool TryRead(long position, out ArchiveMember member)
    {
        member = default;
        if (position < FirstHeader || position > stream.Length - HeaderSize) return false;
        stream.Position = position;
        if (!ReadExactly(stream, _header, HeaderSize)) return false;

        long offset = position + HeaderSize;
        if (!int.TryParse(Encoding.ASCII.GetString(_header, 48, 10), out int size) ||
            size < 0 || size > stream.Length - offset) return false;

        string name = Encoding.ASCII.GetString(_header, 0, 16).Trim();
        if (name.StartsWith("#1/", StringComparison.Ordinal))
        {
            if (!int.TryParse(name.Substring(3), out int length) || length < 0 || length > size)
                return false;
            // Apple stores the index filename in the payload of a #1 member.
            // Read only the fixed prefix needed to distinguish ranlib widths.
            if (position == FirstHeader && length >= 9)
            {
                int count = Math.Min(12, length);
                if (!ReadExactly(stream, _header, count)) return false;
                string prefix = Encoding.ASCII.GetString(_header, 0, count);
                if (prefix.StartsWith("__.SYMDEF", StringComparison.Ordinal)) name = prefix;
            }
            offset += length;
            size -= length;
        }

        member = new ArchiveMember(stream, position, name, offset, size);
        return true;
    }

    internal static bool ReadExactly(Stream stream, byte[] buffer, int count)
    {
        int total = 0;
        while (total < count)
        {
            int read = stream.Read(buffer, total, count - total);
            if (read <= 0) return false;
            total += read;
        }
        return true;
    }
}
