using System.Collections.Generic;

namespace UniFFISharp.Generator.Arbitration;

public sealed class MethodEmissionConfig
{
    public bool EmitMethod { get; set; } = true;
    public bool IsPartial { get; set; } = false;
    public bool SuppressGCTransition { get; set; } = false;

    internal static bool ShouldSuppressGCTransition(
        IReadOnlyDictionary<string, MethodEmissionConfig>? configs, string? owner,
        string pascal, string raw, bool isAsync)
    {
        if (configs == null || isAsync) return false;
        if (!string.IsNullOrEmpty(owner) && configs.TryGetValue($"{owner}.{pascal}", out var qualified)
            && qualified.SuppressGCTransition) return true;
        return (configs.TryGetValue(pascal, out var config) || configs.TryGetValue(raw, out config))
            && config.SuppressGCTransition;
    }
}
