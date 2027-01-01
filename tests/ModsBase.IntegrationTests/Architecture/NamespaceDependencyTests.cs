using System;
using System.Collections.Generic;
using System.Linq;
using Mono.Cecil;
using NetArchTest.Rules;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Architecture;

public sealed class NamespaceDependencyTests
{
    private const string Domain = "DojinshiShop.ZeroDay.Domain";
    private const string Plugin = "DojinshiShop.ZeroDay.Contexts";
    private static readonly string[] Contexts =
    [
        "CounterGoodsLayout",
        "CounterTapestry",
        "FloorPlan",
        "NpcRobotAi",
        "ProtonPerf",
        "VisibilityUi",
        "VisualRendering",
    ];

    public static IEnumerable<object[]> ContextNames =>
        Contexts.Select(context => new object[] { context });

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void BothLayersContainTheContextAndNeverReferenceItsSiblings(string context)
    {
        var domain = Types.FromFile(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayDomain)
        );
        var plugin = Types.FromFile(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayPlugin)
        );

        var domainResult = CheckSiblings(domain, Domain, context);
        var pluginResult = CheckSiblings(plugin, Plugin, context);

        AssertNamespaceExists(AssemblyDependencyTests.ZeroDayDomain, Domain + "." + context);
        AssertNamespaceExists(AssemblyDependencyTests.ZeroDayPlugin, Plugin + "." + context);
        Assert.True(
            domainResult.IsSuccessful,
            string.Join(", ", domainResult.FailingTypeNames ?? [])
        );
        Assert.True(
            pluginResult.IsSuccessful,
            string.Join(", ", pluginResult.FailingTypeNames ?? [])
        );
    }

    [Theory]
    [MemberData(nameof(ContextNames))]
    public void ModuleIsSealedAndLivesAtTheContextBoundary(string context)
    {
        var plugin = Types.FromFile(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayPlugin)
        );

        var result = plugin
            .That()
            .ResideInNamespace(Plugin + "." + context)
            .And()
            .HaveName(context + "Module")
            .Should()
            .BeSealed()
            .GetResult();

        Assert.True(result.IsSuccessful);
        using var metadata = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayPlugin)
        );
        var module = Assert.Single(
            metadata.MainModule.Types,
            type =>
                string.Equals(
                    type.FullName,
                    $"{Plugin}.{context}.{context}Module",
                    StringComparison.Ordinal
                )
        );
        Assert.Contains(
            module.Interfaces,
            candidate =>
                string.Equals(
                    candidate.InterfaceType.FullName,
                    AssemblyDependencyTests.BaseRuntime + ".Hosting.IModModule",
                    StringComparison.Ordinal
                )
        );
    }

    [Theory]
    [InlineData("CounterTapestry")]
    [InlineData("VisibilityUi")]
    public void InitialContextApplicationPoliciesHaveNoRuntimeDependencies(string context)
    {
        string assembly = AssemblyDependencyTests.ZeroDayPlugin;
        string application = $"{Plugin}.{context}.Application";
        var plugin = Types.FromFile(AssemblyDependencyTests.Output(assembly));
        using var metadata = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(assembly)
        );

        var result = plugin
            .That()
            .ResideInNamespace(application)
            .ShouldNot()
            .HaveDependencyOnAny(
                "UnityEngine",
                "BepInEx",
                "HarmonyLib",
                "Hshop",
                "DojinshiShop.ModsBase.Runtime",
                $"{Plugin}.{context}.Infrastructure"
            )
            .GetResult();

        AssertNamespaceExists(assembly, application);
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
        var adapters = CheckParentNamespace(plugin, metadata, $"{Plugin}.{context}");
        Assert.True(adapters.IsSuccessful, string.Join(", ", adapters.FailingTypeNames ?? []));
    }

    [Fact]
    public void ApplicationDependencyOnAParentNamespaceAdapterIsDetected()
    {
        string path = typeof(NamespaceDependencyTests).Assembly.Location;
        using var metadata = AssemblyDefinition.ReadAssembly(path);

        var result = CheckParentNamespace(
            Types.FromFile(path),
            metadata,
            "ArchitectureFixtures.ApplicationBoundary"
        );

        Assert.False(result.IsSuccessful);
        Assert.Contains(
            "ArchitectureFixtures.ApplicationBoundary.Application.InvalidPolicy",
            result.FailingTypeNames
        );
    }

    private static TestResult CheckParentNamespace(
        Types types,
        AssemblyDefinition assembly,
        string context
    )
    {
        string[] adapters = assembly
            .MainModule.Types.Where(type =>
                string.Equals(type.Namespace, context, StringComparison.Ordinal)
            )
            .Select(type => type.FullName)
            .ToArray();
        return types
            .That()
            .ResideInNamespaceStartingWith(context + ".Application")
            .ShouldNot()
            .HaveDependencyOnAny(adapters)
            .GetResult();
    }

    [Fact]
    public void SiblingFieldDependencyIsDetected()
    {
        var fixture = Types.FromFile(typeof(NamespaceDependencyTests).Assembly.Location);

        var result = CheckSiblings(fixture, "ArchitectureFixtures", "CounterGoodsLayout");

        Assert.False(result.IsSuccessful);
        Assert.Contains(
            "ArchitectureFixtures.CounterGoodsLayout.Checkout",
            result.FailingTypeNames
        );
    }

    private static TestResult CheckSiblings(Types types, string layer, string context)
    {
        var selection = types.That().ResideInNamespaceStartingWith(layer + "." + context);
        string[] forbidden = Contexts
            .Where(name => !string.Equals(name, context, StringComparison.Ordinal))
            .SelectMany(name =>
                new[] { layer + "." + name, Domain + "." + name, Plugin + "." + name }
            )
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return selection.ShouldNot().HaveDependencyOnAny(forbidden).GetResult();
    }

    private static void AssertNamespaceExists(string assembly, string expected)
    {
        using var metadata = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(assembly)
        );
        Assert.Contains(
            metadata.MainModule.Types,
            type =>
                string.Equals(type.Namespace, expected, StringComparison.Ordinal)
                || type.Namespace.StartsWith(expected + ".", StringComparison.Ordinal)
        );
    }
}
