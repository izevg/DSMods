using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterPackingFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterStackTests
{
    [Fact]
    public void TidyHeightOpensASiblingPileWhenFloorIsAvailable()
    {
        CounterItemSpec[] books = [Flat(0, 0.11f, 0.17f, 0.09f), Flat(1, 0.11f, 0.17f, 0.09f)];

        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(books, Counter);

        Assert.Collection(
            plan,
            static p => Assert.Equal(0f, p.BaseUp),
            static p => Assert.Equal(0f, p.BaseUp)
        );
    }

    [Fact]
    public void TightFlatPileAdvancesByTheFullThickness()
    {
        var tight = new CounterZoneBounds(0f, 0.12f, 0f, 0.18f);
        CounterItemSpec[] items = [Flat(0, 0.11f, 0.17f, 0.09f), Flat(1, 0.11f, 0.17f, 0.09f)];

        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(items, tight);

        Assert.Collection(
            plan,
            static p => Assert.Equal(0f, p.BaseUp),
            static p => Assert.Equal(0.09f, p.BaseUp)
        );
    }

    [Fact]
    public void LargeSheetsSupportEverySmallFlatItemAndTheRoll()
    {
        CounterItemSpec[] basket =
        [
            Base(0, 0.004f),
            Base(1, 0.004f),
            Base(2, 0.008f),
            Flat(3, 0.128f, 0.182f, 0.016f),
            Flat(4, 0.128f, 0.182f, 0.016f),
            Flat(5, 0.08f, 0.12f, 0.02f),
            Flat(6, 0.08f, 0.12f, 0.02f),
            Flat(7, 0.08f, 0.115f, 0.012f),
            Flat(8, 0.08f, 0.115f, 0.012f),
            CounterItemSpec.RolledTapestry(9),
            Box(10, 0.22f, 0.18f, 0.32f),
        ];

        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(basket, Counter);
        CounterPlacement[] bases = plan.Where(static p => p.LineIndex <= 2).ToArray();
        float baseTop = bases.Max(static p => p.TopUp);
        CounterPlacement figure = Assert.Single(plan, static p => p.LineIndex == 10);

        Assert.Equal(basket.Length, plan.Count);
        Assert.Equal(0f, bases.Min(static p => p.BaseUp));
        Assert.Equal(0.016f, baseTop, precision: 5);
        Assert.All(
            plan.Where(static p => p.LineIndex is >= 3 and <= 9),
            p => Assert.True(p.BaseUp >= baseTop)
        );
        Assert.Equal(0f, figure.BaseUp);
        Assert.All(bases, p => Assert.False(Overlap2D(figure.Footprint, p.Footprint)));
        Assert.Empty(Intersections(plan));
    }
}
