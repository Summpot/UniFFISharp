using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using UniFFISharp.Generator;

namespace UniFFISharp.Tests;

/// <summary>A private library and MSBuild stamp for a single generator test.</summary>
internal sealed class BoltTestLibrary : IDisposable
{
    private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("uniffisharp-");
    public string LibraryPath => Path.Combine(directory.FullName, "mock_native.dll");

    public BoltTestLibrary(string json) : this(Frame(json)) { }

    public BoltTestLibrary(byte[] bytes) => File.WriteAllBytes(LibraryPath, bytes);

    public void Dispose() => directory.Delete(recursive: true);

    public static byte[] Frame(string json)
    {
        byte[] frame = new byte[16 + Encoding.UTF8.GetByteCount(json)];
        "BFFIMD01"u8.CopyTo(frame);
        BinaryPrimitives.WriteUInt64LittleEndian(frame.AsSpan(8), (ulong)(frame.Length - 16));
        Encoding.UTF8.GetBytes(json, frame.AsSpan(16));
        return frame;
    }

    public GeneratorDriver CreateDriver(
        IReadOnlyDictionary<string, string> options,
        CSharpParseOptions? parseOptions = null,
        bool trackSteps = false,
        string? stampSuffix = null)
    {
        var stamp = new Stamp(Path.Combine(directory.FullName, "target.uniffi.stamp"), LibraryPath + stampSuffix);
        return CSharpGeneratorDriver.Create(
            generators: new[] { new UniFFIGenerator().AsSourceGenerator() },
            additionalTexts: new AdditionalText[] { stamp },
            optionsProvider: new OptionsProvider(options),
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackSteps));
    }

    private sealed class Stamp(string path, string content) : AdditionalText
    {
        private readonly SourceText text = SourceText.From(content, Encoding.UTF8);
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default) => text;
    }

    internal sealed class OptionsProvider(IReadOnlyDictionary<string, string> properties) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(properties);
        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;
        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

        private sealed class Options(IReadOnlyDictionary<string, string> values) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, out string value) => values.TryGetValue(key, out value!);
        }
    }
}
