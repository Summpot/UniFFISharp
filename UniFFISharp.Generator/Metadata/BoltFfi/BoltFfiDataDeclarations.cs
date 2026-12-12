using System.Collections.Generic;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

public sealed class BoltFfiRecordDecl
{
    public bool IsDirect { get; set; }
    public BoltFfiCanonicalName Name { get; set; } = new();
    public List<BoltFfiFieldDecl> Fields { get; set; } = new();
    public List<BoltFfiFunctionDecl> Methods { get; set; } = new();
    public string? DocComment { get; set; }

    public static BoltFfiRecordDecl FromJson(JsonNode? node)
    {
        var record = new BoltFfiRecordDecl();
        if (node == null) return record;

        var body = node["Direct"] ?? node["Encoded"] ?? node;
        record.IsDirect = node["Direct"] != null;
        record.DocComment = DeclarationText.Documentation(node, body);
        record.Name = BoltFfiCanonicalName.FromJson(body["name"]);
        BoltFfiFieldDecl.ReadFields(body["fields"], record.Fields);
        return record;
    }
}

public sealed class BoltFfiFieldDecl
{
    public string Name { get; set; } = string.Empty;
    public BoltFfiType Type { get; set; } = new();
    public string? DefaultValue { get; set; }
    public string? DocComment { get; set; }

    internal static void ReadFields(JsonNode? node, List<BoltFfiFieldDecl> fields)
    {
        if (node is not JsonArray array) return;
        foreach (var field in array.Items)
        {
            fields.Add(new BoltFfiFieldDecl
            {
                Name = ParseFieldKey(field["key"]),
                Type = BoltFfiType.FromJson(field["ty"]),
                DefaultValue = DeclarationText.DefaultValue(field),
                DocComment = DeclarationText.Documentation(field)
            });
        }
    }

    private static string ParseFieldKey(JsonNode? key)
    {
        if (key is JsonString text) return text.Value;
        if ((key?["Named"] ?? key?["Name"]) is { } named)
        {
            var name = BoltFfiCanonicalName.FromJson(named);
            return !string.IsNullOrEmpty(name.SourceSpelling) ? name.SourceSpelling! : name.ToSnakeCase();
        }
        if (key?["Index"] is { } index) return $"item_{index.AsInt64()}";
        return key?.AsString() ?? string.Empty;
    }
}

public sealed class BoltFfiEnumDecl
{
    public bool IsCStyle { get; set; }
    public bool IsError { get; set; }
    public BoltFfiCanonicalName Name { get; set; } = new();
    public List<BoltFfiEnumVariant> Variants { get; set; } = new();
    public string? DocComment { get; set; }

    public static BoltFfiEnumDecl FromJson(JsonNode? node)
    {
        var enumDecl = new BoltFfiEnumDecl();
        if (node == null) return enumDecl;

        var body = node["CStyle"] ?? node["Data"] ?? node;
        enumDecl.IsCStyle = node["CStyle"] != null || node["Data"] == null;
        enumDecl.IsError = IsErrorPayload(node) || IsErrorPayload(body);
        enumDecl.DocComment = DeclarationText.Documentation(node, body);
        enumDecl.Name = BoltFfiCanonicalName.FromJson(body["name"]);

        if (body["variants"] is JsonArray variants)
        {
            foreach (var variant in variants.Items)
                enumDecl.Variants.Add(BoltFfiEnumVariant.FromJson(variant));
        }
        return enumDecl;
    }

    private static bool IsErrorPayload(JsonNode node) =>
        node["is_error"]?.AsBool() == true || node["role"]?.AsString() == "ErrorPayload";
}

public sealed class BoltFfiEnumVariant
{
    public string Name { get; set; } = string.Empty;
    public long? Discriminant { get; set; }
    public List<BoltFfiFieldDecl> PayloadFields { get; set; } = new();
    public string? DocComment { get; set; }

    internal static BoltFfiEnumVariant FromJson(JsonNode node)
    {
        var variant = new BoltFfiEnumVariant
        {
            Name = BoltFfiCanonicalName.FromJson(node["name"]).ToPascalCase(),
            Discriminant = node["discriminant"]?.AsInt64() ?? node["tag"]?.AsInt64(),
            DocComment = DeclarationText.Documentation(node)
        };
        // An explicit payload (even Unit) overrides legacy fields.
        var fields = node["payload"] is { } payload
            ? payload["Tuple"] as JsonArray ?? payload["Struct"] as JsonArray
            : node["fields"];
        BoltFfiFieldDecl.ReadFields(fields, variant.PayloadFields);
        return variant;
    }
}

public sealed class BoltFfiConstantDecl
{
    public BoltFfiCanonicalName Name { get; set; } = new();
    public BoltFfiType Type { get; set; } = new();
    public string ValueLiteral { get; set; } = string.Empty;
    public string? DocComment { get; set; }

    public static BoltFfiConstantDecl FromJson(JsonNode? node)
    {
        var c = new BoltFfiConstantDecl();
        if (node == null) return c;
        c.DocComment = DeclarationText.Documentation(node);
        c.Name = BoltFfiCanonicalName.FromJson(node["name"]);
        c.Type = BoltFfiType.FromJson(node["ty"] ?? node["type"]);
        c.ValueLiteral = node["value"]?.ToString() ?? node["literal"]?.ToString() ?? string.Empty;
        return c;
    }
}
