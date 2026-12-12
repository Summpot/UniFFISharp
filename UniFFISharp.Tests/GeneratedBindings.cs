using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using UniFFISharp.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

internal static class GeneratedBindings
{
    // MetadataReference is immutable. Share platform metadata, never syntax
    // trees or compilation state, between otherwise independent test cases.
    private static readonly MetadataReference[] References =
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(FfiBuf).Assembly.Location).Distinct().Select(path => MetadataReference.CreateFromFile(path)).ToArray();

    public static CSharpCompilation Create(params SyntaxTree[] trees) =>
        CSharpCompilation.Create("BindingTests_" + Guid.NewGuid().ToString("N"), trees, References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true));

    public static CSharpCompilation Preview(params string[] sources)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Preview);
        return Create(sources.Select(source => CSharpSyntaxTree.ParseText(source, parse)).ToArray());
    }

    public static GeneratorDriverRunResult RunAndCompile(BoltTestLibrary library,
        IReadOnlyDictionary<string, string> options, string? userSource = null)
    {
        var input = userSource == null ? Create() : Create(CSharpSyntaxTree.ParseText(userSource));
        return library.CreateDriver(options).RunAndCompile(input).GetRunResult();
    }

    public static GeneratorDriver RunAndCompile(this GeneratorDriver driver, Compilation input)
    {
        driver = driver.RunGeneratorsAndUpdateCompilation(input, out var output, out var diagnostics);
        Assert.Null(Assert.Single(driver.GetRunResult().Results).Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        AssertCompiles(output);
        return driver;
    }

    // Replace the P/Invoke surface with counting or fault-injecting exports.
    public static string WithoutImports(string source, int expectedCount)
    {
        var root = CSharpSyntaxTree.ParseText(source).GetRoot();
        var imports = root.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Modifiers.Any(SyntaxKind.ExternKeyword)).ToArray();
        Assert.Equal(expectedCount, imports.Length);
        return root.RemoveNodes(imports, SyntaxRemoveOptions.KeepNoTrivia)!.ToFullString();
    }

    private static Compilation Parse(string[] sources) =>
        Create(sources.Select(source => CSharpSyntaxTree.ParseText(source)).ToArray());

    public static void AssertCompiles(params string[] sources) => AssertCompiles(Parse(sources));

    public static void AssertCompiles(Compilation compilation) => Emit(Stream.Null, compilation);

    public static Assembly Compile(params string[] sources) => Compile(Parse(sources));

    public static Assembly Compile(Compilation compilation)
    {
        using var stream = new MemoryStream();
        Emit(stream, compilation);
        return Assembly.Load(stream.ToArray());
    }

    private static void Emit(Stream target, Compilation compilation)
    {
        var result = compilation.Emit(target);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    }
}
