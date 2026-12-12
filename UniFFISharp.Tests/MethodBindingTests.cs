using System;
using System.Collections.Generic;
using UniFFISharp.Generator;
using UniFFISharp.Generator.Arbitration;
using UniFFISharp.Generator.Metadata;
using UniFFISharp.Generator.Metadata.BoltFfi;
using Xunit;

namespace UniFFISharp.Tests;

public class MethodBindingTests
{
    private static GeneratorSettings Settings(string preference, string warning = "") =>
        new(new BoltTestLibrary.OptionsProvider(new Dictionary<string, string>
        {
            ["build_property.UniFFIEnginePrefer"] = preference,
            ["build_property.UniFFIWarnSuboptimalEngine"] = warning
        }).GlobalOptions);

    private static ComponentInterface Component() => new()
    {
        CrateName = "math",
        Functions = { new FnMetadata { Name = "add_one", ReturnType = UniFFIType.Primitive(TypeKind.Int32) } }
    };

    private static BoltFfiDecl Function() => new()
    {
        Kind = BoltFfiDeclKind.Function,
        Function = new BoltFfiFunctionDecl
        {
            Name = new BoltFfiCanonicalName { Parts = { "add", "one" } },
            Symbol = "add_one",
            ReturnType = BoltFfiType.Primitive(BoltFfiTypeKind.Int32)
        }
    };

    [Theory]
    [InlineData(InteropEngine.Auto, InteropEngine.Auto, true)]
    [InlineData(InteropEngine.Auto, InteropEngine.UniFFI, false)]
    [InlineData(InteropEngine.BoltFFI, InteropEngine.UniFFI, true)]
    [InlineData(InteropEngine.UniFFI, InteropEngine.BoltFFI, false)]
    public void PartialMethodThenClassThenProjectPreferenceSelectsOneImplementation(
        InteropEngine method, InteropEngine owner, bool boltWins)
    {
        var users = new UserSyntaxSnapshot(
            new([new UserPartialMethodInfo("Math", "MathMethods", "AddOne", 0, method, method != InteropEngine.Auto, true),
                 new UserPartialMethodInfo("Elsewhere", "MathMethods", "AddOne", 0, InteropEngine.UniFFI, true)]),
            new([new UserTypePreferenceInfo("Math", "MathMethods", owner)]), default);
        var planner = new MethodBindings(Settings("PreferBoltFFI"), users, (_, _) => throw new InvalidOperationException());
        var (uni, bolt) = planner.ForSharedNamespace("math", "Math", Component(), [Function()]);

        Assert.Equal(boltWins, bolt["AddOne"].EmitMethod);
        Assert.Equal(!boltWins, uni["AddOne"].EmitMethod);
        Assert.Equal(boltWins, bolt["AddOne"].IsPartial);
        Assert.Equal(!boltWins, uni["AddOne"].IsPartial);
        Assert.True(bolt["AddOne"].SuppressGCTransition);
        Assert.True(uni["AddOne"].SuppressGCTransition);
    }

    [Fact]
    public void AsyncAliasesSharePartialOwnershipAndObjectMethodsUseQualifiedKeys()
    {
        var users = new UserSyntaxSnapshot(
            new([new UserPartialMethodInfo("", "MathMethods", "AddOne", 0, InteropEngine.Auto, false),
                 new UserPartialMethodInfo("Math", "Counter", "Reset", 0, InteropEngine.Auto, false)]), default, default);
        var component = Component();
        component.Functions[0].IsAsync = true;
        var decl = Function();
        decl.Function!.IsAsync = true;
        var planner = new MethodBindings(Settings("Auto"), users, (_, _) => throw new InvalidOperationException());
        var (uni, bolt) = planner.ForSharedNamespace("math", "Math", component, [decl]);
        Assert.True(bolt["AddOne"].IsPartial);
        Assert.True(bolt["AddOneAsync"].IsPartial);
        Assert.False(uni["AddOneAsync"].EmitMethod);
        Assert.True(uni["Counter.Reset"].IsPartial);
        Assert.True(bolt["Counter.Reset"].IsPartial);
        Assert.DoesNotContain("Counter.Reset", planner.ForBoltFFI("other", "Elsewhere", [], false)!.Keys);
    }

    [Fact]
    public void AsyncDeclarationDoesNotClaimASynchronousExportInTheOtherEngine()
    {
        var users = new UserSyntaxSnapshot(
            new([new UserPartialMethodInfo("Math", "MathMethods", "AddOneAsync", 1, InteropEngine.BoltFFI, true)]), default, default);
        var planner = new MethodBindings(Settings("Auto"), users, (_, _) => throw new InvalidOperationException());
        var decl = Function();
        decl.Function!.IsAsync = true;
        var (uni, bolt) = planner.ForSharedNamespace("math", "Math", Component(), [decl]);
        Assert.False(uni["AddOne"].IsPartial);
        Assert.False(bolt["AddOne"].IsPartial);
        Assert.True(bolt["AddOneAsync"].IsPartial);
    }

    [Fact]
    public void ExplicitAsyncPreferenceSilencesTheSingleAndPairedMissingExportWarning()
    {
        var users = new UserSyntaxSnapshot(
            new([new UserPartialMethodInfo("Math", "MathMethods", "AddOneAsync", 1, InteropEngine.UniFFI, true)]), default, default);
        var warnings = new List<string>();
        var planner = new MethodBindings(Settings("Auto", "true"), users, (name, _) => warnings.Add(name));
        var component = Component();
        component.Functions[0].IsAsync = true;
        planner.ForUniFFI("math", "Math", component);
        var (uni, _) = planner.ForSharedNamespace("math", "Math", component, []);
        Assert.Empty(warnings);
        Assert.True(uni["AddOne"].IsPartial);
        Assert.True(uni["AddOneAsync"].IsPartial);
    }

    [Theory]
    [InlineData("", "Auto", 1, 0)]
    [InlineData("false", "Auto", 0, 0)]
    [InlineData("true", "Auto", 1, 1)]
    [InlineData("true", "PreferBoltFFI", 0, 1)]
    [InlineData("true", "PreferUniFFI", 0, 0)]
    public void MissingExportWarningDefaultsAndPreferenceScope(string flag, string preference, int paired, int solo)
    {
        var warnings = new List<string>();
        var planner = new MethodBindings(Settings(preference, flag), UserSyntaxSnapshot.Empty,
            (name, decision) => { Assert.Equal(InteropEngine.BoltFFI, decision.OptimalEngine); warnings.Add(name); });
        var (uni, bolt) = planner.ForSharedNamespace("math", "Math", Component(), []);
        Assert.True(uni["AddOne"].EmitMethod);
        Assert.False(bolt["AddOne"].EmitMethod);
        Assert.Equal(paired, warnings.Count);
        warnings.Clear();
        planner.ForUniFFI("math", "Math", Component());
        Assert.Equal(solo, warnings.Count);
        Assert.All(warnings, name => Assert.Equal("AddOne", name));
    }
}
