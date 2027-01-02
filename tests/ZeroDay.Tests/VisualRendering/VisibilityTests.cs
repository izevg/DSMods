using System;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.VisualRendering;
using DojinshiShop.ZeroDay.Domain.VisualRendering.Portals;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.VisualRendering;

public sealed class VisibilityTests
{
    [Fact]
    public void SpotBehindTheNearPlaneCanStillLightTheView()
    {
        Plane[] planes = [new(Vector3.UnitZ, 0f)];
        var behind = new Vector3(0, 0, -3);
        Assert.True(
            VisibilityGeometry.LightIntersects(planes, behind, 6f, Vector3.UnitZ, 0.4f, 0.3f)
        );
        Assert.False(
            VisibilityGeometry.LightIntersects(planes, behind, 6f, -Vector3.UnitZ, 0.4f, 0.3f)
        );
        Assert.True(VisibilityGeometry.LightIntersects(planes, behind, 2.8f, default, 0f, 0.3f));
        Assert.False(VisibilityGeometry.LightIntersects(planes, behind, 2.6f, default, 0f, 0.3f));
    }

    [Fact]
    public void RearCasterSurvivesIfAnyLightCanThrowItsShadowIntoView()
    {
        Plane[] planes = [new(Vector3.UnitZ, 0f)];
        var caster = new VisibilityBox(new(-0.15f, 1.5f, -2f), new(0.15f, 1.8f, -1.7f));
        Assert.False(
            VisibilityGeometry.DirectionalShadowIntersects(planes, caster, -Vector3.UnitY, 0f)
        );
        Assert.True(
            VisibilityGeometry.DirectionalShadowIntersects(
                planes,
                caster,
                Vector3.Normalize(new(0, -0.4f, 1)),
                0f
            )
        );
        Assert.True(
            VisibilityGeometry.DirectionalShadowIntersects(planes, caster, Vector3.UnitX, 0f)
        );
        Assert.False(
            VisibilityGeometry.LocalShadowIntersects(planes, caster, new(0, 1.65f, 1), 8f)
        );
        Assert.True(
            VisibilityGeometry.LocalShadowIntersects(planes, caster, new(0, 1.65f, -3), 8f)
        );
    }

    [Fact]
    public void PortalProximityAndStairBandKeepVisibleGroupsAvailable()
    {
        Plane[] closedView = [new(Vector3.UnitX, -20f)];
        PortalView distant = ShopPortals.Evaluate(closedView, new(-3, 1.6f, -5), true, true, 0.3f);
        PortalView entrance = ShopPortals.Evaluate(
            closedView,
            new(-3, 1.6f, -1.7f),
            true,
            true,
            0.3f
        );
        PortalView stairs = ShopPortals.Evaluate(closedView, new(-4, 2.9f, -7), true, true, 0.3f);
        Assert.False(distant.Boundary);
        Assert.True(entrance.Street);
        Assert.True(stairs.Stairs);
    }

    [Fact]
    public void AtlasCountsFadingAndPointFacesAndNeverInflatesAWeakPreset()
    {
        int high = ShadowAtlasPolicy.Tiles(2048, false);
        Assert.Equal(16, high);
        Assert.Equal(24, ShadowAtlasPolicy.Tiles(1024, true));
        Assert.Equal(8192, ShadowAtlasPolicy.Atlas(8192, 8 * high, true));
        Assert.Equal(8192, ShadowAtlasPolicy.Atlas(8192, 4 * high + 1, true));
        Assert.Equal(4096, ShadowAtlasPolicy.Atlas(8192, 4 * high, true));
        Assert.Equal(8192, ShadowAtlasPolicy.Atlas(8192, 4 * high, false));
        Assert.Equal(2048, ShadowAtlasPolicy.Atlas(2048, 0, true));
    }

    [Fact]
    public void TierDowngradesAfterHalfASecondBeyondTheHysteresisBoundary()
    {
        ShadowTierHistory high = ShadowTierHistory.Select(null, 2f, true, 1f);
        ShadowTierHistory pending = ShadowTierHistory.Select(high, 3.5f, true, 1.25f);
        ShadowTierHistory held = ShadowTierHistory.Select(pending, 3.5f, true, 1.5f);
        ShadowTierHistory demoted = ShadowTierHistory.Select(held, 3.5f, true, 1.75f);
        Assert.Equal(2, high.Tier);
        Assert.Equal(2, pending.Tier);
        Assert.Equal(2, held.Tier);
        Assert.Equal(1, demoted.Tier);
    }

    [Theory]
    [InlineData(-1, 2.5f, true, 2)]
    [InlineData(2, 3.2f, true, 2)]
    [InlineData(2, 3.3f, true, 1)]
    [InlineData(2, 2f, false, 1)]
    [InlineData(0, 5.6f, false, 0)]
    [InlineData(1, 6.2f, false, 1)]
    [InlineData(1, 6.3f, false, 0)]
    public void TierDistanceUsesPreviousTierHysteresis(
        int current,
        float distance,
        bool high,
        int expected
    ) => Assert.Equal(expected, ShadowAtlasPolicy.Tier(current, distance, high));
}
