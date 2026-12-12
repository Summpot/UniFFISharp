using System.Collections.Generic;
using System.Linq;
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

    [Theory]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver { public int Run(int x) => x; }", true)]
    [InlineData("using Jobs; namespace App; public sealed class Sink : IObserver { public int Run(int x) => x; }", true)]
    [InlineData("namespace App; public sealed class Sink : global::Jobs.IObserver { public int Run(int x) => x; }", true)]
    [InlineData("namespace Jobs; public partial interface IObserver { } public class Sink : IObserver { public int Run(int x) => x; }", true)]
    [InlineData("namespace Other; public interface IObserver { } public sealed class Sink : IObserver { }", false)]
    [InlineData("namespace Other; public interface IObserver<T> { } public sealed class Sink : IObserver<int> { }", false)]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver { int IObserver.Run(int x) => x; }", false)]
    [InlineData("namespace Jobs; public sealed class Sink : IObserver { public int Run(int x) => -1; int IObserver.Run(int x) => x; }", false)]
    [InlineData("namespace Jobs; file sealed class Sink : IObserver { public int Run(int x) => x; }", false)]
    [InlineData("namespace Jobs; public partial class Sink : IObserver { public int Run(int x) => x; } public partial class Sink : IObserver { }", true)]
    public void OnlyVisibleImplementationsOfThisInterfaceGetADirectCall(string user, bool direct)
    {
        using var library = new BoltTestLibrary(Library("jobs"));
        var result = GeneratedBindings.RunAndCompile(library, Options, user);
        string code = result.GeneratedTrees.Single(t => t.FilePath.Contains("BoltFFIBindings")).ToString();
        Assert.Equal(direct, code.Contains(".Sink direct0"));
        Assert.DoesNotContain(".Sink direct1", code);
        Assert.Contains("cb.Run(value)", code);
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
        Assert.Contains("cb.Run(value)", jobs);
        Assert.Contains("cb.Run(value)", tasks);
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
}
