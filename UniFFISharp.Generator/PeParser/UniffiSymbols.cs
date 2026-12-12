using System;
using System.Collections.Generic;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.PeParser;

internal sealed class UniffiSymbols
{
    private const string Prefix = "UNIFFI_META";
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);
    internal MetadataAggregator Metadata { get; } = new();

    internal static bool HasPrefix(byte[] data, int offset, int length)
    {
        if (length < Prefix.Length || offset < 0 || offset > data.Length - Prefix.Length) return false;
        for (int i = 0; i < Prefix.Length; i++)
        {
            int value = data[offset + i];
            if (value >= 'a' && value <= 'z') value -= 'a' - 'A';
            if (value != Prefix[i]) return false;
        }
        return true;
    }

    // Retain every export for diagnostics. Only the first definition of a
    // metadata symbol is decoded, even when a library spans many objects.
    internal bool Register(string name)
    {
        Metadata.AllExports.Add(name);
        return name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && _seen.Add(name);
    }

    internal void AddRange(List<(string Name, ArraySegment<byte> Data)> symbols)
    {
        foreach (var (name, data) in symbols)
        {
            if (!Register(name)) continue;
            if (data.Count == 0)
            {
                Metadata.DiscoveredSymbols.Add($"{name} (empty data)");
                continue;
            }

            try
            {
                object? item = new MetadataReader(data.Array!, data.Offset, data.Count).ReadItem();
                if (item == null)
                {
                    Metadata.DiscoveredSymbols.Add($"{name} (item is null)");
                    continue;
                }
                Metadata.DiscoveredSymbols.Add($"{name} (parsed {item.GetType().Name})");
                Metadata.AddItem(item);
            }
            catch (Exception ex)
            {
                Metadata.DiscoveredSymbols.Add($"{name} (read ex: {ex.Message})");
            }
        }
    }
}
