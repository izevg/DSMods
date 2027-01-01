using System;
using DojinshiShop.ModsBase.Domain.Resources;
using DojinshiShop.ModsBase.Runtime.Resources.Binding;
using DojinshiShop.ModsBase.TestKit.Unity;
using UnityEngine;
using Xunit;
using NumericsVector2 = System.Numerics.Vector2;
using NumericsVector3 = System.Numerics.Vector3;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class MeshBindingLodTests
{
    [Fact]
    public void DisposeRestoresLodsAfterTheRequestedSlotsAreMutated()
    {
        using var unity = new MeshBindingLodFixture();
        unity.Lods = [new LOD(0.65f, [])];
        LOD[] slots = [new LOD(0.25f, [])];
        unity.Target.LodSlots = slots;
        var retirement = new RetiredMeshes();
        using var binding = new ProceduralMeshBinding(retirement, (_, _) => unity.StagedMesh);
        binding.Swap(Geometry(), unity.Target);
        slots[0] = new LOD(0.1f, []);

        binding.Dispose();

        Assert.Equal(0.65f, Assert.Single(unity.Lods).screenRelativeTransitionHeight);
    }

    [Fact]
    public void DisposePreservesAReplacementPropertyBlockWhileRestoringBothLods()
    {
        using var unity = new MeshBindingLodFixture();
        unity.InitialMaterials = [FakeUnityObject.CreateLive<Material>()];
        unity.Lods = [new LOD(0.7f, []), new LOD(0.3f, [])];
        unity.Target.LodSlots = [new LOD(0.05f, [])];
        using var binding = new ProceduralMeshBinding(
            new RetiredMeshes(),
            (_, _) => unity.StagedMesh
        );
        binding.Swap(Geometry(), unity.Target);
        MaterialPropertyBlock takeover = MeshBindingLodFixture.CreateBlock();
        unity.SetSlot(0, takeover);

        binding.Dispose();

        Assert.Same(takeover, unity.GetSlot(0));
        Assert.Collection(
            unity.Lods,
            upper => Assert.Equal(0.7f, upper.screenRelativeTransitionHeight),
            lower => Assert.Equal(0.3f, lower.screenRelativeTransitionHeight)
        );
    }

    [Fact]
    public void OpaquePropertyBlocksRequireAnExclusiveRendererBeforeAnyWrite()
    {
        using var unity = new MeshBindingLodFixture();
        unity.InitialMaterials = [FakeUnityObject.CreateLive<Material>()];
        var prior = MeshBindingLodFixture.CreateBlock();
        unity.SetSlot(0, prior);
        unity.Target.PropertyBlocks = [MeshBindingLodFixture.CreateNonEmptyBlock()];
        using var binding = new ProceduralMeshBinding(
            new RetiredMeshes(),
            (_, _) => unity.StagedMesh
        );

        Assert.Throws<InvalidOperationException>(() => binding.Swap(Geometry(), unity.Target));

        Assert.Null(unity.BoundMesh);
        Assert.Same(prior, unity.GetSlot(0));
    }

    [Fact]
    public void ReleasingAnExclusiveRendererRestoresItsPreviousNonemptySlot()
    {
        using var unity = new MeshBindingLodFixture(exclusive: true);
        unity.InitialMaterials = [FakeUnityObject.CreateLive<Material>()];
        var prior = MeshBindingLodFixture.CreateBlock();
        var written = MeshBindingLodFixture.CreateNonEmptyBlock();
        unity.SetSlot(0, prior);
        unity.Target.PropertyBlocks = [written];
        using var binding = new ProceduralMeshBinding(
            new RetiredMeshes(),
            (_, _) => unity.StagedMesh
        );
        binding.Swap(Geometry(), unity.Target);
        Assert.Same(written, unity.GetSlot(0));

        binding.Dispose();

        Assert.Same(prior, unity.GetSlot(0));
    }

    private static MeshGeometryData Geometry() =>
        new(
            [NumericsVector3.Zero, NumericsVector3.UnitX, NumericsVector3.UnitY],
            [NumericsVector3.UnitZ, NumericsVector3.UnitZ, NumericsVector3.UnitZ],
            [NumericsVector2.Zero, NumericsVector2.UnitX, NumericsVector2.UnitY],
            [0, 1, 2],
            [],
            (NumericsVector3.Zero, NumericsVector3.One)
        );

    private sealed class RetiredMeshes : IResourceRetirement<UnityEngine.Object>
    {
        public void Retire(UnityEngine.Object resource) => FakeUnityObject.MarkDestroyed(resource);
    }
}
