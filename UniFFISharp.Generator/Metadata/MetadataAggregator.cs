using System.Collections.Generic;

namespace UniFFISharp.Generator.Metadata;

public class MetadataAggregator
{
    private readonly Dictionary<string, SingleCrateAggregator> _crates = new(System.StringComparer.OrdinalIgnoreCase);
    private readonly List<SingleCrateAggregator> _orderedCrates = new();

    // The first discovered crate remains observable here even when BuildAll
    // filters it out because it has no declarations.
    public ComponentInterface ComponentInterface =>
        (_orderedCrates.Count == 0 ? GetOrCreate("default") : _orderedCrates[0]).ComponentInterface;
    public List<string> DiscoveredSymbols { get; } = new();
    public List<string> AllExports { get; } = new();

    public static string GetCrateName(object item)
    {
        string raw = item switch
        {
            NamespaceMetadata ns => ns.CrateName,
            FnMetadata fn => fn.ModulePath,
            RecordMetadata rec => rec.ModulePath,
            EnumMetadata enm => enm.ModulePath,
            ObjectMetadata obj => obj.ModulePath,
            ConstructorMetadata ctor => ctor.ModulePath,
            MethodMetadata method => method.ModulePath,
            CallbackInterfaceMetadata cbi => cbi.ModulePath,
            TraitMethodMetadata tm => tm.ModulePath,
            _ => string.Empty
        };

        return string.IsNullOrEmpty(raw) ? "default" : BindingNames.CrateFromModulePath(raw);
    }

    private SingleCrateAggregator GetOrCreate(string crateNorm)
    {
        if (!_crates.TryGetValue(crateNorm, out var agg))
        {
            agg = new SingleCrateAggregator(crateNorm);
            _crates[crateNorm] = agg;
            _orderedCrates.Add(agg);
        }
        return agg;
    }

    public void AddItem(object item) => GetOrCreate(GetCrateName(item)).AddItem(item);

    public ComponentInterface Build()
    {
        var all = BuildAll();
        return all.Count > 0 ? all[0] : new ComponentInterface();
    }

    public IReadOnlyList<ComponentInterface> BuildAll()
    {
        var list = new List<ComponentInterface>();
        foreach (var agg in _orderedCrates)
        {
            var ci = agg.Build();
            if (!ci.IsEmpty)
            {
                ci.DiscoveredSymbols = DiscoveredSymbols;
                ci.AllExports = AllExports;
                list.Add(ci);
            }
        }
        return list;
    }
}
