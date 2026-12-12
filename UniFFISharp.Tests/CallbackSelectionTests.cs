using System.Collections.Generic;
using System.Linq;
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
}
