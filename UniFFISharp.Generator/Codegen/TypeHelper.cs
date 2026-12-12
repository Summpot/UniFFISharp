using System.Text;

namespace UniFFISharp.Generator.Codegen;

public static partial class TypeHelper
{
    public static string SanitizeIdentifier(string name, string fallback = "UniffiItem")
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;

        var sb = new StringBuilder(name.Length);
        for (int i = 0; i < name.Length; i++)
        {
            char c = name[i];
            if (char.IsLetterOrDigit(c) || c == '_')
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        string result = sb.ToString().Trim('_');
        if (string.IsNullOrEmpty(result)) return fallback;

        if (char.IsDigit(result[0]))
        {
            result = "_" + result;
        }

        return result;
    }

    public static string EscapeStringLiteral(string value) => Escape(value, quoted: false);

    internal static string DefaultSuffix(string? literal) =>
        literal == null ? "" : " = " + FormatLiteral(literal);

    // UniFFI metadata supplies a formatted literal. BoltFFI can supply either
    // form. Leave existing escapes and caller-provided expressions intact.
    internal static string FormatLiteral(string value) =>
        value is { Length: >= 2 } && value[0] == '"' && value[value.Length - 1] == '"'
            ? Escape(value, quoted: true) : value;

    private static string Escape(string value, bool quoted)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        StringBuilder? result = null;
        int start = 0;
        int end = quoted ? value.Length - 1 : value.Length;
        for (int i = quoted ? 1 : 0; i < end; i++)
        {
            char c = value[i];
            if (quoted)
            {
                if (c == '"') return value; // A compound expression or raw string.
                if (c == '\\') { i++; continue; }
            }
            string? escape = c switch
            {
                '\\' => @"\\",
                '"' => "\\\"",
                '\r' => @"\r",
                '\n' => @"\n",
                '\u0085' => @"\u0085",
                '\u2028' => @"\u2028",
                '\u2029' => @"\u2029",
                '\t' when !quoted => @"\t",
                '\0' when !quoted => @"\0",
                _ => null
            };
            if (escape == null) continue;
            result ??= new StringBuilder(value.Length + 8);
            result.Append(value, start, i - start).Append(escape);
            start = i + 1;
        }
        return result == null ? value : result.Append(value, start, value.Length - start).ToString();
    }

    public static string ToPascalCase(string name) => BindingNames.ToPascalCase(name);

    public static string ToCamelCase(string name) => BindingNames.ToCamelCase(name);

    public static string EscapeIdentifier(string name) => BindingNames.EscapeIdentifier(name);
}
