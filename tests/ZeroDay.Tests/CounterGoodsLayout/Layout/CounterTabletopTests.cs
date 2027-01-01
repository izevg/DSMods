using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterPackingFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterTabletopTests
{
    [Theory]
    [InlineData(4)]
    [InlineData(12)]
    public void MixedBasketsFitWithoutIntersections(int copies)
    {
        CounterItemSpec[] basket = MixedBasket(copies);

        IReadOnlyList<CounterPlacement> placements = CounterLayoutPlanner.PlanUnscanned(
            basket,
            Counter
        );

        Assert.True(
            basket.Length == placements.Count,
            $"Missing lines: {string.Join(", ", basket.Select(static p => p.LineIndex).Except(placements.Select(static p => p.LineIndex)))}. Slots: {string.Join("; ", placements)}"
        );
        Assert.Equal(basket.Length, placements.Select(static p => p.LineIndex).Distinct().Count());
        Assert.All(placements, placement => Assert.True(Counter.Contains(placement.Footprint)));
        Assert.Empty(Intersections(placements));
    }

    [Fact]
    public void TallBoxesStayOnTheCounterBehindTheFrontBooks()
    {
        CounterItemSpec[] basket = MixedBasket(4);

        IReadOnlyList<CounterPlacement> placements = CounterLayoutPlanner.PlanUnscanned(
            basket,
            Counter
        );
        float front = placements.First(static p => p.LineIndex == 10).CenterY;

        Assert.All(
            placements.Where(static p => p.LineIndex < 5),
            static box =>
            {
                Assert.True(box.Upright);
                Assert.Equal(0f, box.BaseUp);
            }
        );
        Assert.All(
            placements.Where(static p => p.LineIndex < 2),
            box => Assert.True(box.CenterY <= front)
        );
    }

    [Fact]
    public void PlanIsDeterministicByOriginalLine()
    {
        CounterItemSpec[] basket = MixedBasket(4);
        IReadOnlyList<CounterPlacement> expected = CounterLayoutPlanner.PlanUnscanned(
            basket,
            Counter
        );

        IReadOnlyList<CounterPlacement> reordered = CounterLayoutPlanner.PlanUnscanned(
            basket.Reverse().ToArray(),
            Counter
        );

        Assert.Equal(expected, reordered);
    }

    private static CounterItemSpec[] MixedBasket(int copies) =>
        new[]
        {
            Box(0, 0.22f, 0.18f, 0.32f),
            Box(1, 0.30f, 0.07f, 0.42f),
            Box(2, 0.21f, 0.06f, 0.30f),
            Box(3, 0.15f, 0.15f, 0.25f),
            Box(4, 0.158f, 0.084f, 0.096f),
        }
            .Concat(Enumerable.Range(10, copies).Select(static i => Base(i, 0.004f)))
            .Concat(
                Enumerable.Range(30, copies).Select(static i => Flat(i, 0.128f, 0.182f, 0.016f))
            )
            .Append(CounterItemSpec.RolledTapestry(50))
            .Append(CounterItemSpec.RolledTapestry(51))
            .ToArray();
}
