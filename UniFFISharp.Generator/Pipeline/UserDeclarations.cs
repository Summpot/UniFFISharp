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
                predicate: static (node, _) => IsCandidate(node),
                transform: static (ctx, ct) => Read(ctx, ct))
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

    private static bool IsCandidate(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax method => method.Modifiers.Any(SyntaxKind.PartialKeyword) &&
                                          method.Body == null && method.ExpressionBody == null,
        ClassDeclarationSyntax type => PreferenceMarkers.IsCandidate(type) || CallbackCandidates.IsCandidate(type),
        _ => false
    };

    private static bool IsSuppressGCTransitionAttribute(AttributeData attr)
    {
        string? attrName = attr.AttributeClass?.Name;
        return string.Equals(attrName, "SuppressGCTransitionAttribute", StringComparison.Ordinal) ||
               string.Equals(attrName, "SuppressGCTransition", StringComparison.Ordinal);
    }

    private static string NamespaceOf(ISymbol symbol) =>
        symbol.ContainingNamespace is { IsGlobalNamespace: false } ns ? ns.ToDisplayString() : string.Empty;

    private static object? Read(GeneratorSyntaxContext ctx, CancellationToken ct)
    {
        if (ctx.Node is MethodDeclarationSyntax methodDecl)
        {
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(methodDecl, ct) as IMethodSymbol;
            if (symbol == null) return null;

            var attributes = symbol.GetAttributes();
            var engine = PreferenceMarkers.Read(attributes);
            if (engine == InteropEngine.Auto && symbol.ContainingType != null)
                engine = PreferenceMarkers.Read(symbol.ContainingType.GetAttributes());

            return new UserPartialMethodInfo(
                containingNamespace: NamespaceOf(symbol),
                containingTypeName: symbol.ContainingType?.Name ?? string.Empty,
                methodName: symbol.Name,
                parameterCount: symbol.Parameters.Length,
                engine: engine,
                hasExplicitOverride: engine != InteropEngine.Auto,
                suppressGCTransition: attributes.Any(IsSuppressGCTransitionAttribute));
        }

        if (ctx.Node is ClassDeclarationSyntax classDecl)
        {
            var symbol = ctx.SemanticModel.GetDeclaredSymbol(classDecl, ct) as INamedTypeSymbol;
            if (symbol == null) return null;

            var engine = PreferenceMarkers.Read(symbol.GetAttributes());
            if (engine != InteropEngine.Auto)
                return new UserTypePreferenceInfo(NamespaceOf(symbol), symbol.Name, engine);

            return CallbackCandidates.Read(ctx.SemanticModel, classDecl, symbol, ct);
        }

        return null;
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
