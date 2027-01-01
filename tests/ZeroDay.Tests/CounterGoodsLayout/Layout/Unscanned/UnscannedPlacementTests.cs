using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterPackingFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class UnscannedPlacementTests
{
    [Fact]
    public void RemovingTheBaseSettlesEachRemainingCopyInItsOwnColumn()
    {
        var middle = CounterPlacement.FromPose(
            Flat(2, 0.16f, 0.22f, 0.03f),
            0.3f,
            0.1f,
            0.04f,
            90f
        );
        var top = CounterPlacement.FromPose(
            Flat(3, 0.16f, 0.22f, 0.01f),
            0.31f,
            0.1f,
            middle.TopUp,
            90f
        );
        var unrelated = CounterPlacement.FromPose(
            Flat(4, 0.16f, 0.22f, 0.02f),
            -0.3f,
            0.1f,
            0f,
            0f
        );

        CounterPlacement settledMiddle = CounterStackSettle.InColumn(middle, [unrelated]);
        CounterPlacement settledTop = CounterStackSettle.InColumn(top, [unrelated, settledMiddle]);

        Assert.Equal(0f, settledMiddle.BaseUp);
        Assert.Equal(settledMiddle.TopUp, settledTop.BaseUp);
        Assert.Equal(
            (middle.CenterX, middle.CenterY, middle.YawDeg),
            (settledMiddle.CenterX, settledMiddle.CenterY, settledMiddle.YawDeg)
        );
        Assert.Equal(
            (top.CenterX, top.CenterY, top.YawDeg),
            (settledTop.CenterX, settledTop.CenterY, settledTop.YawDeg)
        );
    }

    [Fact]
    public void InitialAndIncrementalFlatsAvoidTheSoftAnchorBehindThePos()
    {
        var surface = new CounterSurface(
            new CounterZoneBounds(-0.6f, 0.6f, -0.38f, 0.38f),
            [new("FX_RegisterCounter_POS", -0.17f, 0.17f, 0.04f, 0.15f, 0f, 0.38f)],
            goodsAnchor: (0f, -0.08f)
        );
        CounterItemSpec book = Flat(1, 0.12f, 0.16f, 0.015f);
        CounterPlacement hidden = CounterPlacement.FromPose(book, 0f, -0.08f, 0f, 0f);
        Assert.True(surface.IsPlacementValid(hidden));
        Assert.False(surface.IsVisibleFromClerk(hidden));

        CounterPlacement initial = Assert.Single(
            CounterLayoutPlanner.PlanUnscanned([book], surface)
        );
        CounterPlacement pending = Assert.Single(
            CounterLayoutPlanner.PlanIncrementalUnscanned([], [], [book], surface)
        );

        Assert.True(surface.IsVisibleFromClerk(initial));
        Assert.True(surface.IsVisibleFromClerk(pending));
    }

    [Fact]
    public void AReservedTallBoxKeepsPendingBooksOutOfItsPointerBlindZone()
    {
        var surface = new CounterSurface(
            new CounterZoneBounds(-0.6f, 0.6f, -0.22f, 0.38f),
            [],
            goodsAnchor: (0f, -0.08f)
        );
        CounterItemSpec book = Flat(1, 0.12f, 0.16f, 0.015f);
        CounterPlacement tall = CounterPlacement.FromPose(
            Box(2, 0.34f, 0.1f, 0.42f),
            0f,
            0.12f,
            0f,
            0f
        );

        CounterPlacement unobstructed = Assert.Single(
            CounterLayoutPlanner.PlanIncrementalUnscanned([], [], [book], surface)
        );
        CounterPlacement actual = Assert.Single(
            CounterLayoutPlanner.PlanIncrementalUnscanned([], [], [book], surface, [tall])
        );

        Assert.Equal(0f, unobstructed.CenterX);
        Assert.NotEqual(unobstructed, actual);
        bool exposedAtSide =
            actual.Footprint.MinX < tall.Footprint.MinX - 0.02f
            || actual.Footprint.MaxX > tall.Footprint.MaxX + 0.02f;
        bool inFront = actual.Footprint.MinY > tall.Footprint.MaxY;
        Assert.True(
            exposedAtSide || inFront,
            $"Expected a clickable strip outside the tall box's sightline, got {actual.Footprint}."
        );
    }
}
