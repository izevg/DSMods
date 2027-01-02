using System;
using System.Linq;
using DojinshiShop.ModsBase.IntegrationTests.Architecture;
using Mono.Cecil;
using NetArchTest.Rules;
using Xunit;

namespace DojinshiShop.ModsBase.IntegrationTests.Architecture.Sdk;

public sealed class SdkBoundaryTests
{
    private const string BaseDomainSdk = "DojinshiShop.ModsBase.Domain.Sdk";
    private const string BaseRuntimeSdk = "DojinshiShop.ModsBase.Runtime.Hosting.Sdk";
    private const string BaseRuntimeLod = "DojinshiShop.ModsBase.Runtime.Rendering.Lod";

    [Fact]
    public void DomainSdkHasNoRuntimeGameOrLoaderDependencies()
    {
        var domain = Types.FromFile(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.BaseDomain)
        );

        var result = domain
            .That()
            .ResideInNamespaceStartingWith(BaseDomainSdk)
            .ShouldNot()
            .HaveDependencyOnAny(
                "DojinshiShop.ModsBase.Runtime",
                "DojinshiShop.ZeroDay",
                "UnityEngine",
                "Unity.",
                "BepInEx",
                "HarmonyLib",
                "Hshop"
            )
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void RuntimeLodAndSdkKernelHaveNoGameOrZeroDayDependencies()
    {
        var runtime = Types.FromFile(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.BaseRuntime)
        );

        var lodResult = runtime
            .That()
            .ResideInNamespaceStartingWith(BaseRuntimeLod)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Hshop",
                "DojinshiShop.ZeroDay",
                "Unity.RenderPipelines.Universal",
                "BepInEx"
            )
            .GetResult();
        var kernelResult = runtime
            .That()
            .ResideInNamespaceStartingWith(BaseRuntimeSdk)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Hshop",
                "DojinshiShop.ZeroDay",
                "UnityEngine.Video",
                "Unity.RenderPipelines.Universal"
            )
            .GetResult();

        Assert.True(lodResult.IsSuccessful, string.Join(", ", lodResult.FailingTypeNames ?? []));
        Assert.True(
            kernelResult.IsSuccessful,
            string.Join(", ", kernelResult.FailingTypeNames ?? [])
        );
    }

    [Fact]
    public void PromotedTypesNoLongerExistInZeroDayAssemblies()
    {
        string[] promotedDomainNames =
        [
            "CooperativeFrameBudget",
            "MeshSliceData",
            "MeshSliceSpec",
            "MeshSliceStretcher",
            "FigureGeometry",
            "FigureStreams",
            "FigureCacheFormat",
            "FigureSimplifier",
        ];
        string[] promotedRuntimeNames =
        [
            "FigureUnityMesh",
            "FigureDiskCache",
            "FigureMeshLayout",
            "FigureReadback",
            "FigureWorkers",
        ];

        using var zd = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayDomain)
        );
        using var zp = AssemblyDefinition.ReadAssembly(
            AssemblyDependencyTests.Output(AssemblyDependencyTests.ZeroDayPlugin)
        );

        Assert.DoesNotContain(
            zd.MainModule.Types,
            type => promotedDomainNames.Contains(type.Name, StringComparer.Ordinal)
        );
        Assert.DoesNotContain(
            zp.MainModule.Types,
            type => promotedRuntimeNames.Contains(type.Name, StringComparer.Ordinal)
        );
    }

    [Fact]
    public void ControlFixtureDetectsForbiddenDependencyInSdkBoundaryRule()
    {
        var fixture = Types.FromFile(typeof(SdkBoundaryTests).Assembly.Location);

        var result = fixture
            .That()
            .ResideInNamespaceStartingWith("ArchitectureFixtures.Forbidden")
            .ShouldNot()
            .HaveDependencyOn("Hshop")
            .GetResult();

        Assert.False(result.IsSuccessful);
    }
}
