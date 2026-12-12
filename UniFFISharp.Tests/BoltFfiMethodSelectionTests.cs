using System.Collections.Generic;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class BoltFfiMethodSelectionTests
{
    private static string Generate(Dictionary<string, MethodEmissionConfig> configs)
    {
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
              {"Function":{"name":"read_item","symbol":"read_item","callable":{"execution":"Async"}}},
              {"Class":{"name":"queue","methods":[
                {"name":"read_item","symbol":"queue_read_item","callable":{"execution":"Async"}},
                {"name":"next","symbol":"next_item","callable":{"execution":"Async","returns":{"ty":{"Option":"I32"}}}}
              ]}}
            ]}}}
            """);
        return BoltFfiCodeGenerator.Generate(envelope!, "jobs.dll", "Demo", configs);
    }

    [Fact]
    public void QualifiedAsyncAliasWinsAndHidingAFreeFunctionDoesNotRemoveItsImportOrInstanceMethod()
    {
        string source = Generate(new()
        {
            ["Queue.ReadItemAsync"] = new() { IsPartial = true },
            ["Queue.ReadItem"] = new(),
            ["ReadItemAsync"] = new() { EmitMethod = false },
            ["ReadItem"] = new() { IsPartial = true }
        });
        Assert.DoesNotContain("class JobsMethods", source);
        Assert.Contains("extern nint read_item(", source);
        var assembly = GeneratedBindings.Compile(source, """
            namespace Demo;
            public partial class Queue
            {
                public partial System.Threading.Tasks.Task ReadItemAsync(System.Threading.CancellationToken cancellationToken);
            }
            """);
        var type = assembly.GetType("Demo.Queue", true)!;
        Assert.NotNull(type.GetMethod("ReadItemAsync"));
        Assert.True(typeof(IAsyncEnumerable<int>).IsAssignableFrom(type));
    }

    [Theory]
    [InlineData("ReadItemAsync")]
    [InlineData("ReadItem")]
    [InlineData("read_item")]
    public void UnqualifiedAliasesApplyToBothPublicMethodForms(string alias)
    {
        string source = Generate(new() { [alias] = new() { IsPartial = true } });
        Assert.Contains("public static partial Task ReadItemAsync(", source);
        Assert.Contains("public partial Task ReadItemAsync(", source);
    }
}
