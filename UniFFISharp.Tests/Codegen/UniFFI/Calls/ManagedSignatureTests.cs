using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using UniFFISharp.Generator.Codegen;
using UniFFISharp.Generator.Metadata;
using Xunit;

namespace UniFFISharp.Tests;

public class UniFfiManagedSignatureTests
{
    [Fact]
    public void DefaultValuesAndEscapingMatchAcrossMethodsWhileCallbacksOmitCancellation()
    {
        var integer = UniFFIType.Primitive(TypeKind.Int32);
        var input = new FnParamMetadata { Name = "class", Type = integer, DefaultValue = "42" };
        var component = new ComponentInterface
        {
            CrateName = "demo", Namespace = "Demo",
            Functions =
            {
                new FnMetadata { Name = "get_async", IsAsync = true, ReturnType = integer, Inputs = { input } }
            },
            Objects =
            {
                new ObjectMetadata
                {
                    Name = "session",
                    Constructors = { new ConstructorMetadata { Name = "open", Inputs = { input }, IsAsync = true } },
                    Methods = { new MethodMetadata { Name = "get_async", IsAsync = true, ReturnType = integer, Inputs = { input } } }
                }
            },
            CallbackInterfaces =
            {
                new CallbackInterfaceMetadata
                {
                    Name = "handler",
                    Methods = { new TraitMethodMetadata { Name = "get_async", IsAsync = true, ReturnType = integer, Inputs = { input } } }
                }
            }
        };
        var source = CodeGenerator.Generate(component, "demo.dll");
        Assert.Contains("Task<int> GetAsync(int @class = 42)", source);
        Assert.DoesNotContain("GetAsyncAsync", source);
        var assembly = GeneratedBindings.Compile(source);
        foreach (var type in new[] { "Session", "ISession", "DemoMethods", "IHandler" })
        {
            MethodInfo method = assembly.GetType("Demo." + type, true)!.GetMethod("GetAsync")!;
            Assert.Equal(typeof(Task<int>), method.ReturnType);
            var parameters = method.GetParameters();
            Assert.Equal("class", parameters[0].Name);
            Assert.Equal(42, parameters[0].DefaultValue);
            if (type == "IHandler") Assert.Single(parameters);
            else Assert.Equal(typeof(CancellationToken), parameters.Last().ParameterType);
        }
        var factory = assembly.GetType("Demo.Session", true)!.GetMethod("OpenAsync")!;
        Assert.Equal(42, factory.GetParameters()[0].DefaultValue);
        Assert.Equal(typeof(CancellationToken), factory.GetParameters()[1].ParameterType);
    }
}
