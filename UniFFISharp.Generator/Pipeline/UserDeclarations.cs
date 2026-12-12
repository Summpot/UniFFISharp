using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UniFFISharp.Generator.Arbitration;

namespace UniFFISharp.Generator;

internal static class UserDeclarations
{
    internal static IncrementalValueProvider<UserSyntaxSnapshot> Create(SyntaxValueProvider syntax) =>
        syntax
            .CreateSyntaxProvider(
                predicate: static (node, _) => IsCandidatePartialSyntax(node),
                transform: static (ctx, ct) => ExtractPartialDeclaration(ctx, ct))
            .Where(static item => item != null)
            .Collect()
            .Select(static (items, _) =>
            {
                if (items.IsDefaultOrEmpty) return UserSyntaxSnapshot.Empty;

                var partialMethods = new List<UserPartialMethodInfo>();
                var typePrefs = new List<UserTypePreferenceInfo>();
                var callbackImpls = new List<CallbackImplementationInfo>();
                foreach (var item in items)
                {
                    if (item is UserPartialMethodInfo pm) partialMethods.Add(pm);
                    else if (item is UserTypePreferenceInfo tp) typePrefs.Add(tp);
                    else if (item is CallbackImplementationInfo ci) callbackImpls.Add(ci);
                }

                return new UserSyntaxSnapshot(
                    new EquatableArray<UserPartialMethodInfo>(partialMethods.ToArray()),
                    new EquatableArray<UserTypePreferenceInfo>(typePrefs.ToArray()),
                    new EquatableArray<CallbackImplementationInfo>(callbackImpls.ToArray()));
            });

    private static string? GetSimpleNameText(TypeSyntax type) => type switch
    {
        IdentifierNameSyntax id => id.Identifier.ValueText,
        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        GenericNameSyntax g => g.Identifier.ValueText,
        AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
        _ => null
    };

    private static bool IsCandidatePartialSyntax(SyntaxNode node)
    {
        if (node is MethodDeclarationSyntax m)
        {
            return m.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                   m.Body == null &&
                   m.ExpressionBody == null;
        }
        if (node is ClassDeclarationSyntax c)
        {
            if (c.AttributeLists.Count > 0)
            {
                foreach (var attrList in c.AttributeLists)
                {
                    foreach (var attr in attrList.Attributes)
                    {
                        string? name = GetSimpleNameText(attr.Name);
                        if (name != null &&
                            (name.IndexOf("Prefer", StringComparison.Ordinal) >= 0 ||
                             name.StartsWith("UniFFI", StringComparison.Ordinal) ||
                             name.StartsWith("BoltFFI", StringComparison.Ordinal)))
                        {
                            return true;
                        }
                    }
                }
            }

            if (c.BaseList != null && c.BaseList.Types.Count > 0)
            {
                foreach (var baseType in c.BaseList.Types)
                {
                    string? simpleName = GetSimpleNameText(baseType.Type);
                    if (simpleName != null && simpleName.Length >= 2 && simpleName[0] == 'I' && char.IsUpper(simpleName[1]))
                    {
                        return true;
                    }
                }
            }
        }
        return false;
    }

    private static bool IsSuppressGCTransitionAttribute(AttributeData attr)
    {
        string? attrName = attr.AttributeClass?.Name;
        return string.Equals(attrName, "SuppressGCTransitionAttribute", StringComparison.Ordinal) ||
               string.Equals(attrName, "SuppressGCTransition", StringComparison.Ordinal);
    }

    private static string NamespaceOf(ISymbol symbol) =>
        symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : string.Empty;

    private static object? ExtractPartialDeclaration(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        if (ctx.Node is MethodDeclarationSyntax methodDecl)
        {
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(methodDecl, ct) as IMethodSymbol;
            if (symbol == null) return null;

            string methodName = symbol.Name;
            string typeName = symbol.ContainingType?.Name ?? string.Empty;
            string ns = NamespaceOf(symbol);

            var engine = InteropEngine.Auto;
            bool hasExplicit = false;
            bool suppressGCTransition = false;

            foreach (var attr in symbol.GetAttributes())
            {
                if (!hasExplicit && TryResolveEngine(attr, out var resolved))
                {
                    engine = resolved;
                    hasExplicit = true;
                }
                if (IsSuppressGCTransitionAttribute(attr))
                {
                    suppressGCTransition = true;
                }
            }

            if (!hasExplicit && symbol.ContainingType != null)
            {
                foreach (var attr in symbol.ContainingType.GetAttributes())
                {
                    if (TryResolveEngine(attr, out var resolved))
                    {
                        engine = resolved;
                        hasExplicit = true;
                        break;
                    }
                }
            }

            return new UserPartialMethodInfo(
                containingNamespace: ns,
                containingTypeName: typeName,
                methodName: methodName,
                parameterCount: symbol.Parameters.Length,
                engine: engine,
                hasExplicitOverride: hasExplicit,
                suppressGCTransition: suppressGCTransition
            );
        }

        if (ctx.Node is ClassDeclarationSyntax classDecl)
        {
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(classDecl, ct) as INamedTypeSymbol;
            if (symbol == null) return null;

            string typeName = symbol.Name;
            string ns = NamespaceOf(symbol);

            foreach (var attr in symbol.GetAttributes())
            {
                if (TryResolveEngine(attr, out var resolved))
                {
                    return new UserTypePreferenceInfo(ns, typeName, resolved);
                }
            }

            bool isAccessible = true;
            for (INamedTypeSymbol? cur = symbol; cur != null; cur = cur.ContainingType)
            {
                if (cur.DeclaredAccessibility != Accessibility.Public &&
                    cur.DeclaredAccessibility != Accessibility.Internal)
                {
                    isAccessible = false;
                    break;
                }
            }

            if (!symbol.IsAbstract && !symbol.IsGenericType && isAccessible)
            {
                var ifaces = new List<string>();
                if (classDecl.BaseList != null)
                {
                    foreach (var baseType in classDecl.BaseList.Types)
                    {
                        string name = baseType.Type.ToString();
                        ifaces.Add(name);
                        int lastDot = name.LastIndexOf('.');
                        if (lastDot >= 0) ifaces.Add(name.Substring(lastDot + 1));
                    }
                }
                foreach (var iface in symbol.AllInterfaces)
                {
                    ifaces.Add(iface.Name);
                    ifaces.Add(iface.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat));
                }

                if (ifaces.Count > 0)
                {
                    return new CallbackImplementationInfo(
                        fullyQualifiedTypeName: symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                        typeName: symbol.Name,
                        isSealed: symbol.IsSealed,
                        implementedInterfaces: ifaces
                    );
                }
            }
        }

        return null;
    }

    private static bool TryResolveEngine(AttributeData attr, out InteropEngine engine)
    {
        engine = InteropEngine.Auto;
        string? attrName = attr.AttributeClass?.Name;
        if (string.IsNullOrEmpty(attrName)) return false;

        if (string.Equals(attrName, "PreferUniFFIAttribute", StringComparison.Ordinal) ||
            string.Equals(attrName, "PreferUniFFI", StringComparison.Ordinal))
        {
            engine = InteropEngine.UniFFI;
            return true;
        }

        if (string.Equals(attrName, "PreferBoltFFIAttribute", StringComparison.Ordinal) ||
            string.Equals(attrName, "PreferBoltFFI", StringComparison.Ordinal))
        {
            engine = InteropEngine.BoltFFI;
            return true;
        }

        return false;
    }
}

internal sealed record UserSyntaxSnapshot
{
    internal static readonly UserSyntaxSnapshot Empty = new(
        EquatableArray<UserPartialMethodInfo>.Empty,
        EquatableArray<UserTypePreferenceInfo>.Empty,
        EquatableArray<CallbackImplementationInfo>.Empty);

    internal EquatableArray<UserPartialMethodInfo> PartialMethods { get; }
    internal EquatableArray<UserTypePreferenceInfo> TypePreferences { get; }
    internal EquatableArray<CallbackImplementationInfo> CallbackImplementations { get; }

    internal UserSyntaxSnapshot(
        EquatableArray<UserPartialMethodInfo> partialMethods,
        EquatableArray<UserTypePreferenceInfo> typePreferences,
        EquatableArray<CallbackImplementationInfo> callbackImplementations)
    {
        PartialMethods = partialMethods;
        TypePreferences = typePreferences;
        CallbackImplementations = callbackImplementations;
    }
}
