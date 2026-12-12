using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace UniFFISharp.Generator;

internal static class SyntaxNames
{
    internal static string? Identifier(TypeSyntax type) => type switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => null
    };
}
