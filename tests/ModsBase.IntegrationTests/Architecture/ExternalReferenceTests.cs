using System;
using Mono.Cecil;
using NetArchTest.Rules;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Architecture;

public sealed class ExternalReferenceTests
{
    private const string Runtime = AssemblyDependencyTests.BaseRuntime;

    [Theory]
    [InlineData(AssemblyDependencyTests.BaseDomain)]
    [InlineData(AssemblyDependencyTests.ZeroDayDomain)]
    public void DomainTypesDoNotUseExternalGameOrLoaderApis(string assembly)
    {
        var types = Types.FromFile(AssemblyDependencyTests.Output(assembly));

        var result = CheckDomain(types);

        using var metadata = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(assembly)
        );
        Assert.Contains(
            metadata.MainModule.Types,
            type => type.Namespace.StartsWith(assembly, StringComparison.Ordinal)
        );
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void FullyQualifiedUnityTypeInDomainFieldIsDetected()
    {
        var types = Types.FromFile(typeof(ExternalReferenceTests).Assembly.Location);

        var result = CheckDomain(types);

        Assert.False(result.IsSuccessful);
        Assert.Contains("ArchitectureFixtures.Forbidden.UnityField", result.FailingTypeNames);
    }

    [Fact]
    public void BaseRuntimeUsesGameApisOnlyInThePermittedAdapters()
    {
        var types = Types.FromFile(AssemblyDependencyTests.Output(Runtime));

        var result = CheckGameBoundary(types, Runtime);

        Assert.False(types.ShouldNot().HaveDependencyOn("Hshop").GetResult().IsSuccessful);
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void GameApiOutsidePermittedAdaptersIsDetected()
    {
        var fixture = Types.FromFile(typeof(ExternalReferenceTests).Assembly.Location);

        var result = CheckGameBoundary(fixture, "ArchitectureFixtures.Forbidden");

        Assert.False(result.IsSuccessful);
        Assert.Equal(
            "ArchitectureFixtures.Forbidden.GameField",
            Assert.Single(result.FailingTypeNames!)
        );
    }

    private static TestResult CheckDomain(Types types) =>
        types
            .ShouldNot()
            .HaveDependencyOnAny("UnityEngine", "Unity.", "BepInEx", "HarmonyLib", "Hshop")
            .GetResult();

    private static TestResult CheckGameBoundary(Types types, string scope) =>
        types
            .That()
            .ResideInNamespaceStartingWith(scope)
            .And()
            .HaveDependencyOn("Hshop")
            .Should()
            .MeetCustomRule(new GameBoundary())
            .GetResult();

    private sealed class GameBoundary : ICustomRule
    {
        public bool MeetsRule(TypeDefinition type)
        {
            while (type.DeclaringType is { } parent)
            {
                type = parent;
            }
            return type.FullName
                    is Runtime + ".Isolation.SaveDirectoryIsolation"
                        or Runtime + ".Resources.Lifetime.GameResourceRetirement"
                || string.Equals(
                    type.Namespace,
                    Runtime + ".Verification.World",
                    StringComparison.Ordinal
                )
                || type.Namespace.StartsWith(
                    Runtime + ".Verification.World.",
                    StringComparison.Ordinal
                );
        }
    }
}
