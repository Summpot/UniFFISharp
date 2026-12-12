using System;
using System.Collections.Generic;

namespace UniFFISharp.Generator.Codegen;

// Public parameter names support named arguments. Only generated parameters
// and temporary variables may move out of the way of a user-supplied name.
internal readonly struct ParameterNames
{
    private readonly string[] names;
    private ParameterNames(string[] names) => this.names = names;

    internal static ParameterNames For<T>(IReadOnlyList<T> inputs, Func<T, string> name)
    {
        if (inputs.Count == 0) return new(Array.Empty<string>());
        var names = new string[inputs.Count];
        for (int i = 0; i < inputs.Count; i++) names[i] = BindingNames.ToCamelCase(name(inputs[i]));
        return new(names);
    }

    internal string this[int index] => names[index];
    internal string Cancellation => Generated("cancellationToken");
    internal string CancellationParameter(bool includeDefault) =>
        $"CancellationToken {Cancellation}" + (includeDefault ? " = default" : "");

    internal string Generated(string name)
    {
        while (Array.IndexOf(names, name) >= 0) name = "__" + name;
        return name;
    }
}
