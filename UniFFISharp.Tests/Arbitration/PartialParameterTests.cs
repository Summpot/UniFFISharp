using System.Collections.Generic;
using System.Reflection;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class PartialParameterTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyDefiningDeclarationsAndInterfacesSupplyDefaults(bool bolt)
    {
        var methods = new Dictionary<string, MethodEmissionConfig>
        {
            ["ReadAsync"] = new() { IsPartial = true },
            ["Queue.FetchAsync"] = new() { IsPartial = true }
        };
        string source = bolt ? BoltBindings(methods) : UniBindings(methods);
        const string definitions = """
            using System.Threading;
            using System.Threading.Tasks;
            namespace Jobs;
            public static partial class JobsMethods
            {
                public static partial Task ReadAsync(int limit = 73, CancellationToken cancellationToken = default);
                public static Task ReadAll() => ReadAsync();
            }
            public partial class Queue
            {
                public partial Task FetchAsync(int limit, CancellationToken cancellationToken);
                public Task FetchAll() => ((IQueue)this).FetchAsync();
            }
            """;
        var compilation = GeneratedBindings.Preview(source, definitions);
        var assembly = GeneratedBindings.Compile(compilation);
        ParameterInfo[] Parameters(string type, string method) =>
            assembly.GetType("Jobs." + type, true)!.GetMethod(method)!.GetParameters();

        Assert.Equal(73, Parameters("JobsMethods", "ReadAsync")[0].DefaultValue);
        Assert.True(Parameters("JobsMethods", "ReadAsync")[1].IsOptional);
        Assert.All(Parameters("Queue", "FetchAsync"), p => Assert.False(p.IsOptional));
        Assert.Equal(42, Parameters("IQueue", "FetchAsync")[0].DefaultValue);
        Assert.True(Parameters("IQueue", "FetchAsync")[1].IsOptional);
        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Id == "CS1066");
    }

    private static string BoltBindings(Dictionary<string, MethodEmissionConfig> methods)
    {
        var envelope = BoltFfiMetadataEnvelope.Parse("""
            {"magic":"boltffi.bindings","package":{"name":"jobs"},"bindings":{"Native":{"decls":[
                {"Function":{"name":"read","symbol":"read","callable":{"execution":"Async",
                    "params":[{"name":"limit","ty":"I32","default":"42"}]}}},
                {"Class":{"name":"queue","methods":[{"name":"fetch","symbol":"fetch","callable":{"execution":"Async",
                    "params":[{"name":"limit","ty":"I32","default":"42"}]}}]}}
            ]}}}
            """);
        return BoltFfiCodeGenerator.Generate(envelope!, "jobs.dll", "Jobs", methods);
    }

    private static string UniBindings(Dictionary<string, MethodEmissionConfig> methods)
    {
        var limit = new FnParamMetadata { Name = "limit", Type = UniFFIType.Primitive(TypeKind.Int32), DefaultValue = "42" };
        var component = new ComponentInterface
        {
            CrateName = "jobs", Namespace = "Jobs",
            Functions = { new FnMetadata { Name = "read", IsAsync = true, Inputs = { limit } } },
            Objects =
            {
                new ObjectMetadata
                {
                    Name = "queue",
                    Methods = { new MethodMetadata { Name = "fetch", IsAsync = true, Inputs = { limit } } }
                }
            }
        };
        return CodeGenerator.Generate(component, "jobs.dll", null, new CodeGeneratorOptions { MethodConfigs = methods });
    }
}
