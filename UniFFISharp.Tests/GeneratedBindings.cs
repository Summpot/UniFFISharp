using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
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
        var result = library.CreateDriver(options).RunGeneratorsAndUpdateCompilation(
            input, out var output, out var diagnostics).GetRunResult();
        Assert.Null(Assert.Single(result.Results).Exception);
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        Emit(Stream.Null, output);
        return result;
    }

    public static void AssertCompiles(params string[] sources) => Emit(Stream.Null, sources);

    public static Assembly Compile(params string[] sources)
    {
        using var stream = new MemoryStream();
        Emit(stream, sources);
        return Assembly.Load(stream.ToArray());
    }

    private static void Emit(Stream target, string[] sources)
        => Emit(target, Create(sources.Select(source => CSharpSyntaxTree.ParseText(source)).ToArray()));

    private static void Emit(Stream target, Compilation compilation)
    {
        var result = compilation.Emit(target);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
    }
}
