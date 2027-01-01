using System;
using DojinshiShop.ModsBase.Runtime.Resources.Lifetime;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterTapestry;
using Hshop;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class TapestryVisualTests
{
    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.25001f)]
    public void MatchingArtworkSharesAMeshUntilModuleTeardown(float copyLeft)
    {
        using var fixture = new TapestryVisualFixture(withLod: true, childCollider: false);
        using var teardown = new TeardownScope();
        new CounterTapestryModule().Activate(teardown);
        fixture.Product.frontUV = new Vector4(0.25f, 0f, 1f, 1f);
        Product copy = fixture.AddTapestry(new Vector4(copyLeft, 0f, 1f, 1f));
        Product different = fixture.AddTapestry(new Vector4(0.5f, 0f, 1f, 1f));

        Assert.True(fixture.Stage());
        Assert.True(fixture.Stage(copy));
        Assert.True(fixture.Stage(different));
        GameObject originalRoll = fixture.RollOf(fixture.Product)!;
        Mesh original = Assert.IsType<Mesh>(fixture.RolledMesh(fixture.Product));
        Mesh other = Assert.IsType<Mesh>(fixture.RolledMesh(different));
        Assert.Same(original, fixture.RolledMesh(copy));
        Assert.NotSame(original, other);

        fixture.Restore();
        fixture.Restore(different);

        Assert.Equal(UnityObjectState.Destroyed, UnityObjectGuard.GetState(originalRoll));
        Assert.True(fixture.Enabled(fixture.OriginalCover));
        Assert.True(fixture.Enabled(fixture.OriginalPole));
        Assert.Equal(
            [fixture.OriginalCover, fixture.OriginalPole],
            Assert.Single(fixture.Lods).renderers
        );
        Assert.Equal(TapestryVisualFixture.ShippingBox, fixture.Collider);
        Assert.Same(original, fixture.RolledMesh(copy));
        Assert.True(UnityObjectGuard.IsLive(original));
        Assert.True(UnityObjectGuard.IsLive(other));
        Assert.Empty(fixture.Retired);

        teardown.Dispose();

        Assert.Null(fixture.RollOf(copy));
        Assert.Equal(2, fixture.Retired.Count);
        Assert.Contains(fixture.Retired, mesh => ReferenceEquals(mesh, original));
        Assert.Contains(fixture.Retired, mesh => ReferenceEquals(mesh, other));
        Assert.Equal(UnityObjectState.Destroyed, UnityObjectGuard.GetState(original));
        Assert.Equal(UnityObjectState.Destroyed, UnityObjectGuard.GetState(other));
        Assert.True(UnityObjectGuard.IsLive(fixture.Cover));
        Assert.True(UnityObjectGuard.IsLive(fixture.Pole));
    }

    [Fact]
    public void ExternallyDestroyedMeshIsReplacedForTheSameArtwork()
    {
        using var fixture = new TapestryVisualFixture(withLod: false, childCollider: false);
        using var teardown = new TeardownScope();
        new CounterTapestryModule().Activate(teardown);
        Product copy = fixture.AddTapestry(fixture.Product.frontUV);
        Assert.True(fixture.Stage());
        Mesh destroyed = Assert.IsType<Mesh>(fixture.RolledMesh(fixture.Product));
        FakeUnityObject.MarkDestroyed(destroyed);

        Assert.False(fixture.IsStaged());
        Assert.True(fixture.Stage(copy));
        Mesh replacement = Assert.IsType<Mesh>(fixture.RolledMesh(copy));
        Assert.NotSame(destroyed, replacement);
        Assert.True(UnityObjectGuard.IsLive(replacement));

        teardown.Dispose();

        Assert.Same(replacement, Assert.Single(fixture.Retired));
    }

    [Fact]
    public void ArtworkBeyondCacheCapacitySharesWhileInUseAndRetiresOnLastRelease()
    {
        using var fixture = new TapestryVisualFixture(withLod: false, childCollider: false);
        using var teardown = new TeardownScope();
        new CounterTapestryModule().Activate(teardown);
        for (int i = 1; i <= 64; i++)
        {
            fixture.Product.frontUV = new Vector4(i / 100f, 0f, 1f, 1f);
            Assert.True(fixture.Stage());
            fixture.Restore();
        }

        fixture.Product.frontUV = new Vector4(0.75f, 0f, 1f, 1f);
        Product copy = fixture.AddTapestry(fixture.Product.frontUV);
        Assert.True(fixture.Stage());
        Assert.True(fixture.Stage(copy));
        Mesh shared = Assert.IsType<Mesh>(fixture.RolledMesh(copy));
        Assert.Same(shared, fixture.RolledMesh(fixture.Product));

        fixture.Restore();
        Assert.Empty(fixture.Retired);
        Assert.Same(shared, fixture.RolledMesh(copy));
        fixture.Restore(copy);

        Assert.Same(shared, Assert.Single(fixture.Retired));
        Assert.Equal(UnityObjectState.Destroyed, UnityObjectGuard.GetState(shared));
        teardown.Dispose();
        Assert.Equal(65, fixture.Retired.Count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArrayCoverKeepsItsEffectiveBlockAndHidesThePoleInTheLod(bool indexedBlock)
    {
        using var fixture = new TapestryVisualFixture(withLod: true, childCollider: false);
        using var teardown = new TeardownScope();
        CounterTapestryVisual.Activate(teardown);
        fixture.SetCoverBlock(slot: -1, slice: 11);
        if (indexedBlock)
        {
            fixture.SetCoverBlock(slot: 1, slice: 24);
        }

        Assert.True(fixture.Stage());

        MeshRenderer roll = fixture.RolledRenderer;
        Assert.True(fixture.IsStaged());
        Assert.Same(fixture.Cover, fixture.MaterialAt(roll, 0));
        Assert.Same(fixture.Pole, fixture.MaterialAt(roll, 1));
        Assert.Equal(indexedBlock ? 24 : 11, fixture.CoverBlockAt(roll, 0));
        Assert.Null(fixture.CoverBlockAt(roll, 1));
        Assert.Equal(11, fixture.CoverBlockAt(fixture.OriginalCover, -1));
        Assert.Equal(
            indexedBlock ? 24 : (int?)null,
            fixture.CoverBlockAt(fixture.OriginalCover, 1)
        );
        Assert.False(fixture.Enabled(fixture.OriginalCover));
        Assert.False(fixture.Enabled(fixture.OriginalPole));
        Assert.Same(roll, Assert.Single(Assert.Single(fixture.Lods).renderers));
        Assert.InRange(
            Vector3.Distance(new Vector3(0.044f, 0.27f, 0.044f), fixture.Collider.size),
            0f,
            0.0001f
        );

        fixture.Restore();

        Assert.False(fixture.IsStaged());
        Assert.False(fixture.HasRoll);
        Assert.True(fixture.Enabled(fixture.OriginalCover));
        Assert.True(fixture.Enabled(fixture.OriginalPole));
        Assert.Equal(
            [fixture.OriginalCover, fixture.OriginalPole],
            Assert.Single(fixture.Lods).renderers
        );
        Assert.Equal(TapestryVisualFixture.ShippingBox, fixture.Collider);
        Assert.Equal(11, fixture.CoverBlockAt(fixture.OriginalCover, -1));
        Assert.Equal(
            indexedBlock ? 24 : (int?)null,
            fixture.CoverBlockAt(fixture.OriginalCover, 1)
        );
    }

    [Fact]
    public void RestoreReappliesOriginalLodBoundsAfterSetLodsRecomputesThem()
    {
        using var fixture = new TapestryVisualFixture(withLod: true, childCollider: false);
        using var teardown = new TeardownScope();
        CounterTapestryVisual.Activate(teardown);
        Bounds original = fixture.LodBounds;
        Assert.True(fixture.Stage());
        Assert.NotEqual(original.size.x, fixture.LodBounds.size.x);
        Assert.NotEqual(original.center, fixture.LodBounds.center);

        fixture.Restore();

        Assert.Equal(original.size.x, fixture.LodBounds.size.x);
        Assert.Equal(original.center, fixture.LodBounds.center);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectArtworkWithoutSlotMetadataOrLodsRestoresItsChildColliderOnTeardown(bool skin)
    {
        using var fixture = new TapestryVisualFixture(withLod: false, childCollider: true);
        using var teardown = new TeardownScope();
        CounterTapestryVisual.Activate(teardown);
        fixture.UseDirectArtwork(skin);

        Assert.True(fixture.Stage());

        Assert.Same(fixture.Cover, fixture.MaterialAt(fixture.RolledRenderer, 0));
        Assert.False(fixture.Enabled(fixture.OriginalPole));
        Assert.Empty(fixture.Lods);

        teardown.Dispose();

        Assert.False(fixture.HasRoll);
        Assert.True(fixture.Enabled(fixture.OriginalCover));
        Assert.True(fixture.Enabled(fixture.OriginalPole));
        Assert.Equal(TapestryVisualFixture.ShippingBox, fixture.Collider);
    }

    [Theory]
    [InlineData("format")]
    [InlineData("uv")]
    [InlineData("shader")]
    [InlineData("solid collider")]
    public void UnsupportedTapestryLeavesItsOriginalGeometryInPlace(string missing)
    {
        using var fixture = new TapestryVisualFixture(
            withLod: false,
            childCollider: false,
            trigger: string.Equals(missing, "solid collider", StringComparison.Ordinal)
        );
        using var teardown = new TeardownScope();
        CounterTapestryVisual.Activate(teardown);
        switch (missing)
        {
            case "format":
                fixture.Product.data.format = ProductFormat.Doujin;
                break;
            case "uv":
                fixture.Product.frontUV = Vector4.zero;
                break;
            case "shader":
                fixture.RemoveShader();
                break;
        }

        Assert.False(fixture.Stage());

        Assert.False(fixture.HasRoll);
        Assert.True(fixture.Enabled(fixture.OriginalCover));
        Assert.True(fixture.Enabled(fixture.OriginalPole));
        Assert.Equal(TapestryVisualFixture.ShippingBox, fixture.Collider);
    }
}
