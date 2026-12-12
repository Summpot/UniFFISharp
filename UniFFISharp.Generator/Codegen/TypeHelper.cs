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

    public static string EscapeStringLiteral(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        bool needsEscape = false;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c == '\\' || c == '"' || c == '\r' || c == '\n' || c == '\t' || c == '\0')
            {
                needsEscape = true;
                break;
            }
        }
        if (!needsEscape) return value;

        var sb = new StringBuilder(value.Length + 8);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            switch (c)
            {
                case '\\': sb.Append("\\\\"); break;
                case '"': sb.Append("\\\""); break;
                case '\r': sb.Append("\\r"); break;
                case '\n': sb.Append("\\n"); break;
                case '\t': sb.Append("\\t"); break;
                case '\0': sb.Append("\\0"); break;
                default: sb.Append(c); break;
            }
        }
        return sb.ToString();
    }

    public static string ToPascalCase(string name) => BindingNames.ToPascalCase(name);

    public static string ToCamelCase(string name) => BindingNames.ToCamelCase(name);

    public static string EscapeIdentifier(string name) => BindingNames.EscapeIdentifier(name);
}
