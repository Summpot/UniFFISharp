using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class CallbackSelectionTests
{
    private static byte[] Library(string package) => BoltTestLibrary.Frame("""
        {"magic":"boltffi.bindings","package":{"name":"PACKAGE"},"bindings":{"Native":{"decls":[
          {"Callback":{"name":"observer","methods":[
            {"name":"run","callable":{"params":[{"name":"value","ty":"I32"}],"returns":{"ty":"I32"}}}
          ]}}
        ]}}}
        """.Replace("PACKAGE", package));

    private static readonly Dictionary<string, string> Options = new()
    {
        ["build_metadata.AdditionalFiles.UniFFI"] = "true",
        ["build_property.UniFFIEngine"] = "BoltFFI"
    };

    private static void AssertFallback(string source)
    {
        Assert.Contains("int Run(int value);", source);
        Assert.Contains("private static int RunImpl(ulong handle, int __arg0)", source);
        Assert.Contains("return cb.Run(__arg0);", source);
    }

    [Theory]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver { public int Run(int x) => x; }", true)]
    [InlineData("using Jobs; namespace App; public sealed class Sink : IObserver { public int Run(int x) => x; }", true)]
    [InlineData("namespace App; public sealed class Sink : global::Jobs.IObserver { public int Run(int x) => x; }", true)]
    [InlineData("namespace Jobs; public partial interface IObserver { } public class Sink : IObserver { public int Run(int x) => x; }", true)]
    [InlineData("namespace Other; public interface IObserver { } public sealed class Sink : IObserver { }", false)]
    [InlineData("namespace Other; public interface IObserver<T> { } public sealed class Sink : IObserver<int> { }", false)]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver { int IObserver.Run(int x) => x; }", false)]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver { public int Run(int x) => -1; int IObserver.Run(int x) => x; }", false)]
    [InlineData("using Contract = Jobs.IObserver; namespace Jobs; public sealed class Sink : IObserver { int Contract.Run(int x) => x; }", false)]
    [InlineData("using Contract = Jobs.IObserver; namespace Jobs; public sealed class Sink : IObserver { public int Run(int x) => -1; int Contract.Run(int x) => x; }", false)]
    [InlineData("namespace Jobs; public class Base : IObserver { int IObserver.Run(int x) => x; } public sealed class Sink : Base, IObserver { }", false)]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver, System.IDisposable { public int Run(int x) => x; void System.IDisposable.Dispose() { } }", true)]
    [InlineData("namespace Jobs; file sealed class Sink : IObserver { public int Run(int x) => x; }", false)]
    [InlineData("namespace Jobs; public partial class Sink : IObserver { public int Run(int x) => x; } public partial class Sink : IObserver { }", true)]
    public void OnlyVisibleImplementationsOfThisInterfaceGetADirectCall(string user, bool direct)
    {
        using var library = new BoltTestLibrary(Library("jobs"));
        var result = GeneratedBindings.RunAndCompile(library, Options, user);
        string code = result.GeneratedTrees.Single(t => t.FilePath.Contains("BoltFFIBindings")).ToString();
        Assert.Equal(direct, code.Contains(".Sink direct0"));
        Assert.DoesNotContain(".Sink direct1", code);
        AssertFallback(code);
    }

    [Theory]
    [InlineData("using Jobs; namespace App; public sealed class Sink : IObserver", false)]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver", false)]
    [InlineData("namespace App; public sealed class Sink : Jobs.IObserver", true)]
    [InlineData("namespace App; public sealed class Sink : global::Jobs.IObserver", true)]
    public void SameNamedCallbacksDoNotSpecializeEachOthersImplementations(string declaration, bool qualified)
    {
        byte[] frames = [.. Library("jobs"), .. Library("tasks")];
        using var library = new BoltTestLibrary(frames);
        var result = GeneratedBindings.RunAndCompile(library, Options, declaration + " { public int Run(int x) => x; }");
        var jobs = result.GeneratedTrees.Single(t => t.FilePath.Contains("Bindings.jobs.")).ToString();
        var tasks = result.GeneratedTrees.Single(t => t.FilePath.Contains("Bindings.tasks.")).ToString();
        Assert.Equal(qualified, jobs.Contains(".Sink direct0"));
        Assert.DoesNotContain(".Sink direct0", tasks);
        AssertFallback(jobs);
        AssertFallback(tasks);
    }

    [Fact]
    public void ExplicitAliasInAnotherPartUsesItsOwnSyntaxTree()
    {
        using var library = new BoltTestLibrary(Library("jobs"));
        var input = GeneratedBindings.Create(
            CSharpSyntaxTree.ParseText("namespace Jobs; public sealed partial class Sink : IObserver { }"),
            CSharpSyntaxTree.ParseText("using Contract = Jobs.IObserver; namespace Jobs; partial class Sink { int Contract.Run(int x) => x; }"));
        var result = library.CreateDriver(Options).RunAndCompile(input).GetRunResult();
        string code = result.GeneratedTrees.Single(t => t.FilePath.Contains("BoltFFIBindings")).ToString();
        Assert.DoesNotContain(".Sink direct0", code);
        AssertFallback(code);
    }

    [Fact]
    public void AmbiguityAcrossLibrariesAndEnginesDoesNotMutateCandidates()
    {
        var uni = new ComponentInterface
        {
            CrateName = "first",
            CallbackInterfaces = { new() { Name = "event_sink" } }
        };
        var bolt = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"second"},"bindings":{"Native":{"decls":[
              {"Callback":{"name":{"parts":["event","sink"]},"methods":[]}}
            ]}}}
            """)!;
        var first = new ExtractedLibraryMetadata("1", "first.dll", [uni], []);
        var second = new ExtractedLibraryMetadata("2", "second.dll", [], [bolt]);
        var candidate = new CallbackImplementationInfo("global::App.Sink", "Sink", true,
            ["IEventSink", "global::First.IEventSink", "IObserver"]);
        var filtered = Assert.Single(CallbackTargets.Select([candidate], [first, second]));
        Assert.Equal(new[] { "global::First.IEventSink", "IObserver" }, filtered.ImplementedInterfaces);
        Assert.Same(candidate, Assert.Single(CallbackTargets.Select([candidate], [first])));
        Assert.Equal(3, candidate.ImplementedInterfaces.Count);
    }

    [Theory]
    [InlineData("public sealed class Helper : System.IDisposable { public void Dispose() { } }")]
    [InlineData("public interface ITask { } public class Helper : ITask { }")]
    public void RenamingAnUnrelatedImplementationKeepsTheOutputCached(string helper)
    {
        using var library = new BoltTestLibrary(Library("jobs"));
        var candidate = CSharpSyntaxTree.ParseText(
            "namespace Jobs; public class Sink : IObserver { public int Run(int x) => x; }");
        var before = CSharpSyntaxTree.ParseText(helper);
        var after = CSharpSyntaxTree.ParseText(helper.Replace("Helper", "Other"));
        var input = GeneratedBindings.Create(candidate, before);
        var driver = library.CreateDriver(Options, trackSteps: true).RunAndCompile(input);
        var renamed = input.ReplaceSyntaxTree(before, after);
        driver = driver.RunAndCompile(renamed);

        var result = Assert.Single(driver.GetRunResult().Results);
        Assert.Contains(".Sink direct0", result.GeneratedSources.Single(s => s.HintName.StartsWith("BoltFFI")).SourceText.ToString());
        Assert.NotEmpty(result.TrackedOutputSteps);
        foreach (var step in result.TrackedOutputSteps.Values.SelectMany(steps => steps))
            Assert.All(step.Outputs, o => Assert.Equal(IncrementalStepRunReason.Cached, o.Reason));

        var newCandidate = CSharpSyntaxTree.ParseText(candidate.ToString().Replace("Sink", "Listener"));
        driver = driver.RunAndCompile(renamed.ReplaceSyntaxTree(candidate, newCandidate));
        var changed = Assert.Single(driver.GetRunResult().Results);
        string code = changed.GeneratedSources.Single(s => s.HintName.StartsWith("BoltFFI")).SourceText.ToString();
        Assert.Contains(".Listener direct0", code);
        Assert.DoesNotContain(".Sink direct0", code);
    }
}
