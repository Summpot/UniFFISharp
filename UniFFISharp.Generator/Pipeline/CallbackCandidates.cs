using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UniFFISharp.Generator.Arbitration;

namespace UniFFISharp.Generator;

internal static class CallbackCandidates
{
    internal static bool IsCandidate(ClassDeclarationSyntax type)
    {
        if (type.BaseList == null) return false;
        foreach (var baseType in type.BaseList.Types)
        {
            if (SyntaxNames.Identifier(baseType.Type) is { Length: >= 2 } name &&
                name[0] == 'I' && char.IsUpper(name[1]))
                return true;
        }
        return false;
    }

    internal static CallbackImplementationInfo? Read(SemanticModel model, ClassDeclarationSyntax declaration,
        INamedTypeSymbol symbol, CancellationToken ct)
    {
        if (symbol.IsAbstract || declaration.BaseList == null) return null;
        for (var type = symbol; type != null; type = type.ContainingType)
        {
            if (type.IsFileLocal || type.IsGenericType ||
                type.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal))
                return null;
        }

        var interfaces = new List<string>();
        foreach (var baseType in declaration.BaseList.Types)
        {
            // Generated interfaces are often unresolved at this stage. Retain
            // their spelling, but never reduce a bound or qualified type to a suffix.
            string? name = model.GetTypeInfo(baseType.Type, ct).Type switch
            {
                null or { TypeKind: TypeKind.Error } => baseType.Type.ToString(),
                INamedTypeSymbol { TypeKind: TypeKind.Interface, IsGenericType: false } iface
                    when CanExtendGeneratedInterface(iface, ct) =>
                    iface.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                _ => null
            };
            if (name != null) interfaces.Add(name);
        }
        if (interfaces.Count == 0) return null;

        // An explicit implementation can coexist with a different public method
        // of the same name. Only interface dispatch selects the intended member.
        for (var owner = symbol; owner != null && interfaces.Count > 0 &&
             SymbolEqualityComparer.Default.Equals(owner.ContainingAssembly, model.Compilation.Assembly);
             owner = owner.BaseType)
        {
            RemoveExplicitImplementations(model, owner, interfaces, ct);
        }

        return interfaces.Count == 0 ? null : new CallbackImplementationInfo(
            symbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat), symbol.Name, symbol.IsSealed, interfaces);
    }

    private static void RemoveExplicitImplementations(SemanticModel model, INamedTypeSymbol owner,
        List<string> interfaces, CancellationToken ct)
    {
        foreach (var member in owner.GetMembers())
        {
            if (member is not IMethodSymbol { MethodKind: MethodKind.ExplicitInterfaceImplementation }) continue;
            foreach (var syntax in member.DeclaringSyntaxReferences)
            {
                if (syntax.GetSyntax(ct) is not MethodDeclarationSyntax { ExplicitInterfaceSpecifier: { } specifier }) continue;
                // A base type or another partial declaration can have its own aliases.
                if (model.SyntaxTree != specifier.SyntaxTree)
                    model = model.Compilation.GetSemanticModel(specifier.SyntaxTree);
                var name = specifier.Name;
                string contract = model.GetTypeInfo(name, ct).Type?.Name ?? name.GetLastToken().ValueText;
                interfaces.RemoveAll(i => i == contract || i.EndsWith("." + contract, StringComparison.Ordinal));
            }
        }
    }

    // A bound interface can only be part of a generated contract via a
    // top-level partial declaration in this compilation. Framework interfaces
    // and ordinary user interfaces should never invalidate binding output.
    private static bool CanExtendGeneratedInterface(INamedTypeSymbol iface, CancellationToken ct) =>
        iface.ContainingType == null && !iface.IsFileLocal && iface.DeclaringSyntaxReferences.Any(reference =>
            reference.GetSyntax(ct) is InterfaceDeclarationSyntax declaration &&
            declaration.Modifiers.Any(SyntaxKind.PartialKeyword));
}
