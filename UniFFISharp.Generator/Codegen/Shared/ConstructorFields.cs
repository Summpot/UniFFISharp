using System;
using System.Collections.Generic;
using System.Linq;

namespace UniFFISharp.Generator.Codegen;

/// <summary>Keep Rust wire order independent of C#'s required-before-optional rule.</summary>
internal readonly struct ConstructorFields<T>
{
    private readonly IReadOnlyList<T> wire;
    internal IReadOnlyList<T> Parameters { get; }

    internal ConstructorFields(IReadOnlyList<T> fields, Func<T, bool> optional)
    {
        wire = Parameters = fields;
        bool seenOptional = false;
        foreach (var field in fields)
        {
            if (optional(field)) seenOptional = true;
            else if (seenOptional)
            {
                Parameters = fields.OrderBy(optional).ToArray();
                break;
            }
        }
    }

    internal string ReadArguments(Func<T, string> parameterName, Func<T, string> read, bool alwaysNamed = false)
    {
        // C# evaluates named arguments in source order, including reads that advance the cursor.
        // A constructor supplied by the other engine can have a different order.
        if (!alwaysNamed && ReferenceEquals(Parameters, wire)) return string.Join(", ", wire.Select(read));
        return string.Join(", ", wire.Select(field => $"{parameterName(field)}: {read(field)}"));
    }
}
