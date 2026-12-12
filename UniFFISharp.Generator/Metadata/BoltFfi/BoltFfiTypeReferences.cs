using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace UniFFISharp.Generator.Metadata.BoltFfi;

// Each declaration kind has its own ID space. Forward references require a
// complete index before any signature or nested field can be resolved.
internal sealed class BoltFfiTypeReferences
{
    private readonly Dictionary<(BoltFfiTypeKind, string), string> names = new();
    private readonly Dictionary<(BoltFfiTypeKind, string), bool> directLayout = new();

    internal static void Resolve(List<BoltFfiDecl> declarations)
    {
        var references = new BoltFfiTypeReferences();
        foreach (var decl in declarations) references.Index(decl);
        foreach (var decl in declarations) references.ResolveDeclaration(decl);
    }

    private void Index(BoltFfiDecl decl)
    {
        var raw = decl.RawNode;
        if (decl.Record is { } record)
        {
            var node = raw?["Record"];
            var id = node?["Direct"]?["id"] ?? node?["Encoded"]?["id"] ?? node?["id"];
            Register(BoltFfiTypeKind.Record, id, record.Name, record.IsDirect);
        }
        if (decl.Enum is { } en)
        {
            var node = raw?["Enum"];
            var id = node?["CStyle"]?["id"] ?? node?["Data"]?["id"] ?? node?["id"];
            Register(BoltFfiTypeKind.Enum, id, en.Name, en.IsCStyle);
        }
        if (decl.Class is { } cls) Register(BoltFfiTypeKind.Class, raw?["Class"]?["id"], cls.Name);
        if (decl.Callback is { } cb) Register(BoltFfiTypeKind.Callback, raw?["Callback"]?["id"], cb.Name);
    }

    private void Register(BoltFfiTypeKind kind, JsonNode? id, BoltFfiCanonicalName name, bool? direct = null)
    {
        string? key = id?.ToString();
        string spelling = name.ToPascalCase();
        if (!string.IsNullOrEmpty(key))
        {
            names[(kind, key!)] = spelling;
            if (direct.HasValue) directLayout[(kind, key!)] = direct.Value;
        }
        if (direct.HasValue) directLayout[(kind, spelling)] = direct.Value;
    }

    private void ResolveDeclaration(BoltFfiDecl decl)
    {
        if (decl.Function is { } function) ResolveCall(function);
        if (decl.Class is { } cls)
        {
            foreach (var init in cls.Initializers) ResolveCall(init, cls.Name);
            foreach (var method in cls.Methods) ResolveCall(method);
        }
        if (decl.Record is { } record)
            foreach (var field in record.Fields) ResolveType(field.Type);
        if (decl.Enum is { } en)
            foreach (var variant in en.Variants)
                foreach (var field in variant.PayloadFields) ResolveType(field.Type);
        if (decl.Callback is { } callback)
        {
            // The callback ABI carries a return value and parameters, without an error slot.
            foreach (var method in callback.Methods)
            {
                ResolveType(method.ReturnType);
                ResolveParameters(method);
            }
        }
        ResolveType(decl.Stream?.Owner);
        ResolveType(decl.Stream?.ItemType);
        ResolveType(decl.Constant?.Type);
    }

    private void ResolveCall(BoltFfiFunctionDecl function, BoltFfiCanonicalName? initializerFor = null)
    {
        if (initializerFor == null) ResolveType(function.ReturnType);
        else function.ReturnType = BoltFfiType.Class(initializerFor.ToPascalCase());
        ResolveType(function.ErrorType);
        ResolveParameters(function);
    }

    private void ResolveParameters(BoltFfiFunctionDecl function)
    {
        foreach (var param in function.Parameters) ResolveType(param.Type);
    }

    private void ResolveType(BoltFfiType? type)
    {
        if (type == null) return;
        var kind = type.Kind;
        if (kind is BoltFfiTypeKind.Record or BoltFfiTypeKind.Enum or BoltFfiTypeKind.Class or BoltFfiTypeKind.Callback)
        {
            if (names.TryGetValue((kind, type.CustomTypeName), out var name))
                type.CustomTypeName = name;

            // A later definition can change the layout for an earlier ID with the same name.
            if (directLayout.TryGetValue((kind, type.CustomTypeName), out bool direct))
            {
                if (kind == BoltFfiTypeKind.Record) type.IsDirectRecord = direct;
                if (kind == BoltFfiTypeKind.Enum) type.IsCStyleEnum = direct;
            }
        }

        if (type.InnerType == null && type.KeyType == null && type.ValueType == null) return;
        RuntimeHelpers.EnsureSufficientExecutionStack();
        ResolveType(type.InnerType);
        ResolveType(type.KeyType);
        ResolveType(type.ValueType);
    }
}
