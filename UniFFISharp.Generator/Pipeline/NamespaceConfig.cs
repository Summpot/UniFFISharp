using System;
using System.Collections.Generic;

namespace UniFFISharp.Generator;

internal sealed class NamespaceConfig
{
    public string RootNamespace { get; }
    public Dictionary<string, string> CrateMappings { get; } = new(StringComparer.OrdinalIgnoreCase);

    public NamespaceConfig(string rawConfig)
    {
        RootNamespace = string.Empty;
        if (string.IsNullOrWhiteSpace(rawConfig)) return;

        rawConfig = DecodeRawConfig(rawConfig.Trim());

        var tokens = rawConfig.Split(new[] { ',', '|', ';' }, StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            var trimmed = token.Trim();
            if (trimmed.Length == 0) continue;

            int eqIndex = trimmed.IndexOf('=');
            if (eqIndex < 0)
            {
                if (string.IsNullOrEmpty(RootNamespace))
                {
                    RootNamespace = BindingNames.UnqualifyNamespace(trimmed).TrimStart();
                }
            }
            else
            {
                string crateKey = BindingNames.NormalizeCrate(trimmed.Substring(0, eqIndex).Trim());
                string nsVal = trimmed.Substring(eqIndex + 1).Trim();
                CrateMappings[crateKey] = nsVal;
            }
        }
    }

    public string ResolveNamespace(string crateName, bool isRootCrate)
    {
        string crateNorm = BindingNames.NormalizeCrate(crateName);
        if (CrateMappings.TryGetValue(crateNorm, out var mappedVal))
        {
            if (mappedVal.StartsWith("global::", StringComparison.OrdinalIgnoreCase))
            {
                return mappedVal.Substring("global::".Length).Trim();
            }
            if (string.IsNullOrEmpty(mappedVal))
            {
                return RootNamespace;
            }
            if (!string.IsNullOrEmpty(RootNamespace))
            {
                return $"{RootNamespace}.{mappedVal.TrimStart('.')}";
            }
            return mappedVal.TrimStart('.');
        }

        if (isRootCrate)
        {
            return !string.IsNullOrEmpty(RootNamespace) ? RootNamespace : BindingNames.ToPascalCase(crateName);
        }

        string subNs = BindingNames.ToPascalCase(crateName);
        return !string.IsNullOrEmpty(RootNamespace) ? $"{RootNamespace}.{subNs}" : subNs;
    }

    private static string DecodeRawConfig(string raw)
    {
        if (raw.StartsWith("base64:", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var base64Part = raw.Substring("base64:".Length).Trim();
                var bytes = Convert.FromBase64String(base64Part);
                return System.Text.Encoding.UTF8.GetString(bytes);
            }
            catch
            {
                return raw;
            }
        }

        if (raw.StartsWith("hex:", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var hexPart = raw.Substring("hex:".Length).Trim();
                if (hexPart.Length % 2 == 0)
                {
                    var bytes = new byte[hexPart.Length / 2];
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        bytes[i] = Convert.ToByte(hexPart.Substring(i * 2, 2), 16);
                    }
                    return System.Text.Encoding.UTF8.GetString(bytes);
                }
            }
            catch
            {
                return raw;
            }
        }

        if (raw.IndexOf('%') >= 0)
        {
            try
            {
                return Uri.UnescapeDataString(raw);
            }
            catch
            {
                return raw;
            }
        }

        return raw;
    }
}
