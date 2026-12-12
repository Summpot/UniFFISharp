using System;
using System.Collections.Generic;
using System.Text;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

/// <summary>
/// Root envelope stored in the .boltffi or __DATA,__boltffi linker section.
/// Header: BFFIMD01 (8 bytes) + Length (8 bytes u64 le) + JSON payload.
/// </summary>
public sealed class BoltFfiMetadataEnvelope
{
    public string Magic { get; set; } = string.Empty;
    public BoltFfiFormat Format { get; set; } = new();
    public string Surface { get; set; } = string.Empty;
    public BoltFfiPackageInfo Package { get; set; } = new();
    public string ContractHash { get; set; } = string.Empty;
    public BoltFfiSerializedBindings Bindings { get; set; } = new();
    public string RawJson { get; set; } = string.Empty;

    public bool IsValid => Magic == "boltffi.bindings";

    public static BoltFfiMetadataEnvelope? Parse(string json)
    {
        try
        {
            var node = JsonNode.Parse(json);
            var env = FromJson(node);
            if (env != null) env.RawJson = json;
            return env;
        }
        catch
        {
            return null;
        }
    }

    public static BoltFfiMetadataEnvelope? FromJson(JsonNode? node)
    {
        if (node == null) return null;
        var env = new BoltFfiMetadataEnvelope
        {
            Magic = node["magic"]?.AsString() ?? string.Empty,
            Surface = node["surface"]?.AsString() ?? string.Empty,
            ContractHash = node["contract_hash"]?.ToString() ?? string.Empty
        };

        if (node["format"] is JsonObject fmtObj)
        {
            env.Format = new BoltFfiFormat
            {
                Major = (ushort)(fmtObj["major"]?.AsInt64() ?? 0),
                Minor = (ushort)(fmtObj["minor"]?.AsInt64() ?? 0)
            };
        }

        if (node["package"] is JsonObject pkgObj)
        {
            env.Package = BoltFfiPackageInfo.FromJson(pkgObj);
        }

        if (node["bindings"] is JsonObject bndObj)
        {
            env.Bindings = BoltFfiSerializedBindings.FromJson(bndObj);
        }

        return env;
    }
}

public sealed class BoltFfiFormat
{
    public ushort Major { get; set; }
    public ushort Minor { get; set; }
}

public sealed class BoltFfiPackageInfo
{
    public BoltFfiCanonicalName Name { get; set; } = new();
    public string? Version { get; set; }

    public string PackageName => Name.ToSnakeCase();

    public static BoltFfiPackageInfo FromJson(JsonNode? node)
    {
        var pkg = new BoltFfiPackageInfo();
        if (node == null) return pkg;

        pkg.Name = BoltFfiCanonicalName.FromJson(node["name"]);
        pkg.Version = node["version"]?.AsString();
        return pkg;
    }
}

public sealed class BoltFfiCanonicalName
{
    public List<string> Parts { get; set; } = new();
    public string? SourceSpelling { get; set; }

    public string ToPascalCase()
    {
        if (Parts.Count == 0) return SourceSpelling ?? string.Empty;
        var sb = new StringBuilder();
        foreach (var part in Parts)
        {
            foreach (var word in part.Split(new[] { '_', '-' }, StringSplitOptions.RemoveEmptyEntries))
            {
                sb.Append(char.ToUpperInvariant(word[0]));
                if (word.Length > 1) sb.Append(word.Substring(1));
            }
        }
        return sb.ToString();
    }

    public string ToCamelCase()
    {
        string pascal = ToPascalCase();
        if (string.IsNullOrEmpty(pascal)) return string.Empty;
        return char.ToLowerInvariant(pascal[0]) + (pascal.Length > 1 ? pascal.Substring(1) : string.Empty);
    }

    public string ToSnakeCase() => string.Join("_", Parts);

    public override string ToString() => ToPascalCase();

    public static BoltFfiCanonicalName FromJson(JsonNode? node)
    {
        var name = new BoltFfiCanonicalName();
        if (node == null) return name;

        if (node is JsonString str)
        {
            name.Parts.Add(str.Value);
            return name;
        }

        if (node["parts"] is JsonArray partsArr)
        {
            foreach (var item in partsArr.Items)
            {
                string? s = item.AsString();
                if (!string.IsNullOrEmpty(s)) name.Parts.Add(s!);
            }
        }

        name.SourceSpelling = node["source_spelling"]?.AsString();
        return name;
    }
}

public sealed class BoltFfiSerializedBindings
{
    public BoltFfiNativeBindings? Native { get; set; }

    public static BoltFfiSerializedBindings FromJson(JsonNode? node)
    {
        var bnd = new BoltFfiSerializedBindings();
        if (node == null) return bnd;

        if (node["Native"] is JsonObject natObj)
        {
            bnd.Native = BoltFfiNativeBindings.FromJson(natObj);
        }
        return bnd;
    }
}

public sealed class BoltFfiNativeBindings
{
    public BoltFfiPackageInfo Package { get; set; } = new();
    public List<BoltFfiDecl> Decls { get; set; } = new();

    public static BoltFfiNativeBindings FromJson(JsonNode? node)
    {
        var nat = new BoltFfiNativeBindings();
        if (node == null) return nat;

        nat.Package = BoltFfiPackageInfo.FromJson(node["package"]);
        if (node["decls"] is JsonArray declsArr)
        {
            foreach (var item in declsArr.Items)
            {
                var decl = BoltFfiDecl.FromJson(item);
                if (decl != null)
                {
                    nat.Decls.Add(decl);
                }
            }

            BoltFfiTypeReferences.Resolve(nat.Decls);
        }
        return nat;
    }
}

public enum BoltFfiDeclKind
{
    Unknown,
    Record,
    Enum,
    Function,
    Class,
    Callback,
    Stream,
    Constant,
    CustomType
}

public sealed class BoltFfiDecl
{
    public BoltFfiDeclKind Kind { get; set; }
    public BoltFfiRecordDecl? Record { get; set; }
    public BoltFfiEnumDecl? Enum { get; set; }
    public BoltFfiFunctionDecl? Function { get; set; }
    public BoltFfiClassDecl? Class { get; set; }
    public BoltFfiCallbackDecl? Callback { get; set; }
    public BoltFfiStreamDecl? Stream { get; set; }
    public BoltFfiConstantDecl? Constant { get; set; }
    public JsonNode? RawNode { get; set; }

    public string DeclName => Kind switch
    {
        BoltFfiDeclKind.Record when Record != null => Record.Name.ToPascalCase(),
        BoltFfiDeclKind.Enum when Enum != null => Enum.Name.ToPascalCase(),
        BoltFfiDeclKind.Function when Function != null => Function.Name.ToPascalCase(),
        BoltFfiDeclKind.Class when Class != null => Class.Name.ToPascalCase(),
        BoltFfiDeclKind.Callback when Callback != null => Callback.Name.ToPascalCase(),
        BoltFfiDeclKind.Stream when Stream != null => Stream.Name.ToPascalCase(),
        BoltFfiDeclKind.Constant when Constant != null => Constant.Name.ToPascalCase(),
        _ => string.Empty
    };

    public static BoltFfiDecl? FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj) return null;

        var decl = new BoltFfiDecl { RawNode = node };

        foreach (var kv in obj.Properties)
        {
            switch (kv.Key)
            {
                case "Record":
                    decl.Kind = BoltFfiDeclKind.Record;
                    decl.Record = BoltFfiRecordDecl.FromJson(kv.Value);
                    break;
                case "Function":
                    decl.Kind = BoltFfiDeclKind.Function;
                    decl.Function = BoltFfiFunctionDecl.FromJson(kv.Value);
                    break;
                case "Enum":
                    decl.Kind = BoltFfiDeclKind.Enum;
                    decl.Enum = BoltFfiEnumDecl.FromJson(kv.Value);
                    break;
                case "Class":
                    decl.Kind = BoltFfiDeclKind.Class;
                    decl.Class = BoltFfiClassDecl.FromJson(kv.Value);
                    break;
                case "Callback":
                    decl.Kind = BoltFfiDeclKind.Callback;
                    decl.Callback = BoltFfiCallbackDecl.FromJson(kv.Value);
                    break;
                case "Stream":
                    decl.Kind = BoltFfiDeclKind.Stream;
                    decl.Stream = BoltFfiStreamDecl.FromJson(kv.Value);
                    break;
                case "Constant":
                    decl.Kind = BoltFfiDeclKind.Constant;
                    decl.Constant = BoltFfiConstantDecl.FromJson(kv.Value);
                    break;
                case "CustomType":
                    decl.Kind = BoltFfiDeclKind.CustomType;
                    break;
                default:
                    decl.Kind = BoltFfiDeclKind.Unknown;
                    break;
            }
        }

        return decl;
    }
}

internal static class DeclarationText
{
    internal static string? Documentation(JsonNode node, JsonNode? body = null)
    {
        static string? Read(JsonNode n) =>
            n["doc"]?.AsString() ?? n["docstring"]?.AsString() ?? n["comment"]?.AsString();

        var doc = Read(node);
        return string.IsNullOrEmpty(doc) && body != null ? Read(body) : doc;
    }

    internal static string? DefaultValue(JsonNode node) =>
        node["default"]?.AsString() ?? node["default_value"]?.AsString();
}
