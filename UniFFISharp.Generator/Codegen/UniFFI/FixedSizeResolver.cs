using System;
using System.Collections.Generic;
using System.Linq;
using UniFFISharp.Generator.Metadata;

namespace UniFFISharp.Generator.Codegen;

// One cache per component emission. Zero is a valid size for an empty record.
internal sealed class FixedSizeResolver(ComponentInterface? component)
{
    private const int Variable = -1;
    private HashSet<string>? _flatEnumNames;
    private Dictionary<string, RecordMetadata>? _records;
    private readonly Dictionary<string, int> _sizes = new(StringComparer.Ordinal);

    internal bool TryGetSize(UniFFIType type, out int size)
    {
        int width = Lookup(type, out var record);
        if (record != null) width = Measure(record);
        size = Math.Max(width, 0);
        return width >= 0;
    }

    // A cache miss on a local record returns its definition to the traversal.
    private int Lookup(UniFFIType type, out RecordMetadata? pending)
    {
        pending = null;
        if (type.Kind is TypeKind.Interface or TypeKind.CallbackInterface) return 8;
        if (component == null || type.Kind is not (TypeKind.Record or TypeKind.Enum))
            return TypeHelper.TryGetFixedAllocationSize(type, out int width) ? width : Variable;
        if (TypeHelper.ExternalCrate(type, component.CrateName) != null) return Variable;

        if (type.Kind == TypeKind.Enum)
        {
            _flatEnumNames ??= new HashSet<string>(
                component.Enums.Where(e => e.IsFlat).Select(e => e.Name), StringComparer.Ordinal);
            return _flatEnumNames.Contains(type.Name) ? 4 : Variable;
        }

        if (_sizes.TryGetValue(type.Name, out int cached)) return cached;
        if (_records == null)
        {
            _records = new Dictionary<string, RecordMetadata>(StringComparer.Ordinal);
            foreach (var record in component.Records)
                if (!_records.ContainsKey(record.Name)) _records.Add(record.Name, record);
        }

        // Until all fields succeed, a back edge, missing definition or dynamic
        // child makes every record on this path variable.
        _sizes[type.Name] = Variable;
        _records.TryGetValue(type.Name, out pending);
        return Variable;
    }

    private int Measure(RecordMetadata record)
    {
        // A chain of separate declarations can exceed the metadata type-depth
        // limit. Keep the parent position and partial sum off the call stack.
        Stack<(RecordMetadata Record, int Next, int Total)>? parents = null;
        int next = 0, total = 0;
        while (true)
        {
            int width;
            if (next == record.Fields.Count)
            {
                _sizes[record.Name] = total;
                if (parents == null || parents.Count == 0) return total;
                width = total;
                (record, next, total) = parents.Pop();
            }
            else
            {
                width = Lookup(record.Fields[next++].Type, out var child);
                if (child != null)
                {
                    (parents ??= new()).Push((record, next, total));
                    record = child;
                    next = total = 0;
                    continue;
                }
            }

            if (width < 0 || width > int.MaxValue - total) return Variable;
            total += width;
        }
    }
}
