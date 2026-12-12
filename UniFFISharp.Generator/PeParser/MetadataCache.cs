using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UniFFISharp.Generator.PeParser;

internal static class LibraryFiles
{
    internal static bool IsArchive(string path) =>
        path.EndsWith(".lib", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".a", StringComparison.OrdinalIgnoreCase);

    // Only UniFFI looks beside a dynamic library for static metadata.
    // An empty or unreadable sidecar must not hide the next candidate.
    internal static IEnumerable<string> Candidates(string fullPath, bool includeSidecars)
    {
        if (includeSidecars && !IsArchive(fullPath))
        {
            string lib = Path.ChangeExtension(fullPath, ".lib");
            if (File.Exists(lib)) yield return lib;
            string archive = Path.ChangeExtension(fullPath, ".a");
            if (File.Exists(archive)) yield return archive;
        }
        yield return fullPath;
    }
}

internal sealed class MetadataCache<T>(bool includeSidecars)
{
    private readonly ConcurrentDictionary<string, Entry> _entries = new(
        Path.DirectorySeparatorChar == '\\' ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    // A cache hit depends on the complete fallback chain. For example, an
    // unchanged but empty .lib can cause us to read a changing .a or .dll.
    private sealed class Entry((string Path, long Ticks, long Length)[] files, IReadOnlyList<T> value)
    {
        internal (string Path, long Ticks, long Length)[] Files { get; } = files;
        internal IReadOnlyList<T> Value { get; } = value;
    }

    private (string Path, long Ticks, long Length)[] Snapshot(string fullPath) =>
        LibraryFiles.Candidates(fullPath, includeSidecars).Select(static path =>
        {
            var info = new FileInfo(path);
            return (path, info.LastWriteTimeUtc.Ticks, info.Length);
        }).ToArray();

    internal bool IsCached(string path, long ticks, long length)
    {
        try
        {
            string key = Path.GetFullPath(path);
            return _entries.TryGetValue(key, out var entry) &&
                   entry.Files[0].Ticks == ticks && entry.Files[0].Length == length &&
                   entry.Files.SequenceEqual(Snapshot(key));
        }
        catch
        {
            return false;
        }
    }

    internal IReadOnlyList<T> Read(string path, byte[]? bytes,
        Func<string, byte[]?, IReadOnlyList<T>> extract)
    {
        string key = Path.GetFullPath(path);
        var files = Snapshot(key);
        if (_entries.TryGetValue(key, out var cached) && cached.Files.SequenceEqual(files))
            return cached.Value;

        for (int i = 0; i < files.Length - 1; i++)
        {
            try
            {
                var sidecar = extract(files[i].Path, null);
                if (sidecar.Count == 0) continue;
                _entries[key] = new Entry(files, sidecar);
                return sidecar;
            }
            catch
            {
                // Continue with the next archive or the original library.
            }
        }

        var result = extract(key, files.Length == 1 ? bytes : null);
        _entries[key] = new Entry(files, result);
        return result;
    }
}
