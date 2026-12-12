using System.Collections.Generic;

namespace UniFFISharp.Generator.Metadata;

public class SingleCrateAggregator
{
    private readonly ComponentInterface _ci;
    private readonly Dictionary<string, ObjectMetadata> _objectsByName = new(System.StringComparer.OrdinalIgnoreCase);
    private readonly List<ConstructorMetadata> _pendingConstructors = new();
    private readonly List<MethodMetadata> _pendingMethods = new();
    private readonly Dictionary<string, CallbackInterfaceMetadata> _callbacksByName = new(System.StringComparer.OrdinalIgnoreCase);
    private readonly List<TraitMethodMetadata> _pendingTraitMethods = new();

    public ComponentInterface ComponentInterface => _ci;

    public SingleCrateAggregator(string crateName)
    {
        _ci = new ComponentInterface
        {
            CrateName = crateName,
            Namespace = crateName
        };
    }

    public void AddItem(object item)
    {
        switch (item)
        {
            case NamespaceMetadata ns:
                _ci.CrateName = ns.CrateName;
                _ci.Namespace = ns.Name;
                break;
            case FnMetadata fn:
                _ci.Functions.Add(fn);
                break;
            case RecordMetadata rec:
                _ci.Records.Add(rec);
                break;
            case EnumMetadata enm:
                _ci.Enums.Add(enm);
                break;
            case ObjectMetadata obj:
                _objectsByName[obj.Name] = obj;
                _ci.Objects.Add(obj);
                break;
            case ConstructorMetadata ctor:
                _pendingConstructors.Add(ctor);
                break;
            case MethodMetadata method:
                _pendingMethods.Add(method);
                break;
            case CallbackInterfaceMetadata cbi:
                _callbacksByName[cbi.Name] = cbi;
                _ci.CallbackInterfaces.Add(cbi);
                break;
            case TraitMethodMetadata tm:
                _pendingTraitMethods.Add(tm);
                break;
        }
    }

    public ComponentInterface Build()
    {
        // Exports can precede their owner. Constructors establish the fallback
        // module before methods, regardless of discovery order. Consume each
        // pending item once even when Build and BuildAll share this instance.
        foreach (var ctor in _pendingConstructors)
            GetOrCreateObject(ctor.SelfName, ctor.ModulePath).Constructors.Add(ctor);
        _pendingConstructors.Clear();

        foreach (var method in _pendingMethods)
            GetOrCreateObject(method.SelfName, method.ModulePath).Methods.Add(method);
        _pendingMethods.Clear();

        foreach (var method in _pendingTraitMethods)
        {
            if (!_callbacksByName.TryGetValue(method.TraitName, out var callback))
            {
                callback = new CallbackInterfaceMetadata { ModulePath = method.ModulePath, Name = method.TraitName };
                AddItem(callback);
            }
            callback.Methods.Add(method);
        }
        _pendingTraitMethods.Clear();

        foreach (var callback in _ci.CallbackInterfaces)
            callback.Methods.Sort(static (a, b) => a.Index.CompareTo(b.Index));

        return _ci;
    }

    private ObjectMetadata GetOrCreateObject(string name, string modulePath)
    {
        if (!_objectsByName.TryGetValue(name, out var obj))
        {
            obj = new ObjectMetadata { Name = name, ModulePath = modulePath };
            AddItem(obj);
        }
        return obj;
    }
}
