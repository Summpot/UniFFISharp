using System;
using System.Collections.Generic;
using System.Text;
using UniFFISharp.Generator.Metadata.BoltFfi;

namespace UniFFISharp.Generator.Codegen;

internal sealed partial class BoltFfiEmitter
{
    private static string ManagedName(BoltFfiFunctionDecl function) =>
        BindingNames.WithAsyncSuffix(ToPascal(function.Name), function.IsAsync);

    // Qualified keys take priority for instance members. Free and instance methods
    // both accept the managed name, the unsuffixed name and the original snake case.
    private static Arbitration.MethodEmissionConfig? ManagedConfig(
        IReadOnlyDictionary<string, Arbitration.MethodEmissionConfig>? configs,
        BoltFfiFunctionDecl method, string? owner = null)
    {
        if (configs == null) return null;
        string pascal = ToPascal(method.Name);
        string name = ManagedName(method);
        if (owner != null && (configs.TryGetValue($"{owner}.{name}", out var cfg) ||
                              configs.TryGetValue($"{owner}.{pascal}", out cfg)))
            return cfg;
        return configs.TryGetValue(name, out cfg) || configs.TryGetValue(pascal, out cfg) ||
               configs.TryGetValue(method.Name.ToSnakeCase(), out cfg) ? cfg : null;
    }

    private readonly struct MethodSignature(BoltFfiFunctionDecl function)
    {
        internal ParameterNames Names { get; } = ParameterNames.For(function.Parameters, static p => p.Name);

        internal IEnumerable<NativeParameter> NativeParameters(BoltFfiEmitter owner)
        {
            for (int i = 0; i < function.Parameters.Count; i++)
                yield return new NativeParameter(owner, function.Parameters[i].Type, Names[i]);
        }

        internal string Parameters(bool includeDefaults = true)
        {
            var parameters = new List<string>();
            for (int i = 0; i < function.Parameters.Count; i++)
            {
                var p = function.Parameters[i];
                parameters.Add(Parameter(p.Type, Names[i], includeDefaults ? p.DefaultValue : null));
            }
            return string.Join(", ", parameters);
        }

        internal string Declare(string name, string result, bool includeDefaults = true)
        {
            string parameters = Parameters(includeDefaults);
            if (function.IsAsync)
            {
                result = result == "void" ? "Task" : $"Task<{result}>";
                if (parameters.Length > 0) parameters += ", ";
                parameters += "CancellationToken cancellationToken = default";
            }
            return $"{result} {name}({parameters})";
        }

        internal void AppendDocumentation(StringBuilder sb, bool hasCancellation)
        {
            AppendDocComment(sb, function.DocComment, "        ");
            for (int i = 0; i < function.Parameters.Count; i++)
                AppendParamComment(sb, Names[i], function.Parameters[i].DocComment, "        ");
            if (hasCancellation)
                AppendParamComment(sb, "cancellationToken", "A token to monitor for cancellation requests.", "        ");
        }
    }

    private static string ToPascal(string name) => TypeHelper.ToPascalCase(name);
    private static string ToPascal(BoltFfiCanonicalName name) => name.ToPascalCase();

    private static string ToCamel(string name) => TypeHelper.ToCamelCase(name);
    private static string ToCamel(BoltFfiCanonicalName name) => name.ToCamelCase();

    private static void AppendDocComment(StringBuilder sb, string? docComment, string indent) =>
        AppendDocumentation(sb, docComment, indent, null);

    private static void AppendParamComment(StringBuilder sb, string paramName, string? docComment, string indent) =>
        AppendDocumentation(sb, docComment, indent, paramName);

    private static void AppendDocumentation(StringBuilder sb, string? text, string indent, string? parameter)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        string start = parameter == null ? "summary" : $"param name=\"{parameter.TrimStart('@')}\"";
        string end = parameter == null ? "summary" : "param";
        sb.AppendLine($"{indent}/// <{start}>");
        foreach (var line in text!.Trim().Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None))
            sb.AppendLine($"{indent}/// {line.TrimEnd()}");
        sb.AppendLine($"{indent}/// </{end}>");
    }

    private static bool HasDefault(string? rawDefault) => !string.IsNullOrWhiteSpace(rawDefault);

    private static string Parameter(BoltFfiType type, string name, string? rawDefault)
    {
        string declaration = $"{MapType(type)} {name}";
        if (!HasDefault(rawDefault)) return declaration;
        return $"{declaration} = {FormatDefaultValue(rawDefault!.Trim(), type)}";
    }

    private static string FormatDefaultValue(string rawDefault, BoltFfiType type)
    {
        while (type.Kind == BoltFfiTypeKind.Option)
        {
            if (rawDefault.Equals("None", StringComparison.OrdinalIgnoreCase) || rawDefault.Equals("null", StringComparison.OrdinalIgnoreCase))
                return "null";
            if (type.InnerType == null) return rawDefault;
            type = type.InnerType;
        }

        if (type.Kind == BoltFfiTypeKind.String)
        {
            if (rawDefault.StartsWith("\"") && rawDefault.EndsWith("\""))
                return rawDefault;
            return $"\"{TypeHelper.EscapeStringLiteral(rawDefault)}\"";
        }

        if (type.Kind == BoltFfiTypeKind.Bool)
        {
            return rawDefault.Equals("true", StringComparison.OrdinalIgnoreCase) ? "true" : "false";
        }

        string? suffix = type.Kind switch
        {
            BoltFfiTypeKind.Float32 => "f",
            BoltFfiTypeKind.Int64 => "L",
            BoltFfiTypeKind.UInt64 => "UL",
            BoltFfiTypeKind.UInt32 => "U",
            _ => null
        };
        return suffix != null && !rawDefault.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? rawDefault + suffix
            : rawDefault;
    }
}
