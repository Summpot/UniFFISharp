using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

[assembly: InternalsVisibleTo("UniFFISharp.Tests")]

namespace UniFFISharp.Generator;

[Generator]
public class UniFFIGenerator : IIncrementalGenerator
{
    static UniFFIGenerator() => AnalyzerDependencies.Initialize();

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        context.RegisterPostInitializationOutput(PreferenceMarkers.Emit);

        var settingsProvider = context.AnalyzerConfigOptionsProvider
            .Select(static (options, _) => new GeneratorSettings(options.GlobalOptions));

        var langVersionProvider = context.ParseOptionsProvider
            .Select((options, _) => options is CSharpParseOptions csOptions ? csOptions.LanguageVersion : LanguageVersion.Default);

        var engineProvider = settingsProvider.Select(static (settings, _) => settings.Engine);
        var inputs = LibraryInputs.Create(context, engineProvider)
            .Combine(settingsProvider)
            .Combine(langVersionProvider)
            .Combine(UserDeclarations.Create(context.SyntaxProvider));

        context.RegisterSourceOutput(inputs, static (productionContext, pair) =>
        {
            var (((libraryMetadatas, settings), langVersion), userSyntaxSnapshot) = pair;
            var output = new BindingOutput(settings, langVersion, userSyntaxSnapshot,
                (hint, source) => productionContext.AddSource(hint, SourceText.From(source, Encoding.UTF8, SourceHashAlgorithm.Sha256)),
                productionContext.ReportDiagnostic);

            output.Emit(libraryMetadatas.Where(library => File.Exists(library.LibraryPath)).ToArray());
        });
    }
}
