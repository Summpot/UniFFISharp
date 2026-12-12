using System;
using System.Collections.Generic;
using System.Text;

namespace UniFFISharp.Generator;

// Name matching in arbitration and C# emission must use the same spelling.
// BoltFFI canonical name parts are decoded separately by its metadata reader.
internal static class BindingNames
{
    internal static string NormalizeCrate(string crate) => crate.Replace('-', '_');

    internal static string CrateFromModulePath(string path)
    {
        int separator = path.IndexOf("::", StringComparison.Ordinal);
        return NormalizeCrate(separator < 0 ? path : path.Substring(0, separator));
    }

    // Compare and declare the namespace itself. Qualify references when emitting them.
    internal static string UnqualifyNamespace(string ns) =>
        ns.StartsWith("global::", StringComparison.Ordinal) ? ns.Substring("global::".Length) : ns;

    // UniFFI has historically normalized the configured namespace when
    // declaring it. References to that declaration must use the same spelling.
    internal static string UniFfiNamespace(string? configured, string declared, string crate)
    {
        string name = string.IsNullOrEmpty(configured) ? declared : configured!;
        return ToPascalCase(string.IsNullOrEmpty(name) ? crate : UnqualifyNamespace(name));
    }

    internal static string MethodsClass(string pascalCrate) => pascalCrate + "Methods";

    internal static string CallbackInterface(string pascalName) => "I" + pascalName.TrimStart('@');

    internal static string WithAsyncSuffix(string name, bool isAsync = true) =>
        isAsync && !name.EndsWith("Async") ? name + "Async" : name;

    internal static string UniFfiMethod(string name, bool isAsync) =>
        WithAsyncSuffix(ToPascalCase(name), isAsync);

    // UniFFI configuration historically checks the PascalCase and native
    // spellings first. A declaration written with the generated Async suffix
    // must also apply when the planner visits its unsuffixed alias.
    internal static T? FindFunction<T>(IReadOnlyDictionary<string, T>? index, string pascal, bool isAsync,
        string? raw = null) where T : class
    {
        if (index == null) return null;
        if (index.TryGetValue(pascal, out var item) || (raw != null && index.TryGetValue(raw, out item)))
            return item;
        return isAsync && index.TryGetValue(WithAsyncSuffix(pascal), out item) ? item : null;
    }

    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "if", "implicit", "in", "int", "interface", "internal", "is", "lock",
        "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed",
        "short", "sizeof", "stackalloc", "static", "string", "struct", "switch", "this", "throw",
        "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort", "using",
        "virtual", "void", "volatile", "while"
    };

    internal static string ToPascalCase(string name)
    {
        if (string.IsNullOrEmpty(name)) return string.Empty;
        var sb = new StringBuilder(name.Length);
        bool newPart = true;
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (c == '_' || c == '-' || c == ' ')
            {
                newPart = true;
                continue;
            }

            char clean = (char.IsLetterOrDigit(c) || c == '.' || c == ':') ? c : '_';
            if (newPart)
            {
                sb.Append(char.ToUpperInvariant(clean));
                newPart = false;
            }
            else
            {
                sb.Append(clean);
            }
        }
        string result = sb.ToString();
        if (string.IsNullOrEmpty(result)) return "Item";
        if (char.IsDigit(result[0])) result = "_" + result;
        return EscapeIdentifier(result);
    }

    internal static string ToCamelCase(string name)
    {
        string pascal = ToPascalCase(name);
        if (string.IsNullOrEmpty(pascal)) return string.Empty;
        bool hasAt = pascal.StartsWith("@");
        string clean = hasAt ? pascal.Substring(1) : pascal;
        string camel = char.ToLowerInvariant(clean[0]) + clean.Substring(1);
        return EscapeIdentifier(camel);
    }

    internal static string EscapeIdentifier(string name)
    {
        if (ReservedKeywords.Contains(name))
        {
            return "@" + name;
        }
        return name;
    }
}
