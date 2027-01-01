using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterPackingFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterPackingAllocationTests
{
    [Fact]
    public void ReserveProbeAndBothReflowSolversShareTheSameEvaluationLimit()
    {
        var surface = CounterSurface.FromZone(Counter);
        var budget = new CounterScanBudget(1);
        CounterItemSpec item = TcgBox(0);
        _ = CounterLayoutPlanner.CanRevealIndividually([item], surface, [], budget);

        var incremental = CounterLayoutPlanner.PlanIncrementalUnscanned(
            [],
            [],
            [item],
            surface,
            [],
            preferGoodsSide: true,
            budget
        );
        var full = CounterLayoutPlanner.PlanUnscanned(
            [item],
            surface,
            out CounterLayoutPlanMetrics metrics,
            [],
            preferGoodsSide: true,
            budget
        );

        Assert.Empty(incremental);
        Assert.Empty(full);
        Assert.True(metrics.BudgetExhausted);
        Assert.Equal(1, budget.Evaluations);
    }

    [Fact]
    public void HeldReservePreservesSingleBudgetCapWhileUnlockingReflow()
    {
        var surface = CounterSurface.FromZone(Counter);
        var budget = new CounterScanBudget(200);
        budget.HoldReserve(199);
        CounterItemSpec item = TcgBox(0);
        _ = CounterLayoutPlanner.CanRevealIndividually([item], surface, [], budget);
        bool blockedBeforeRelease = !budget.TryEvaluate();

        budget.ReleaseReserve();
        IReadOnlyList<CounterPlacement> placed = CounterLayoutPlanner.PlanIncrementalUnscanned(
            [],
            [],
            [item],
            surface,
            [],
            preferGoodsSide: true,
            budget
        );

        Assert.True(blockedBeforeRelease);
        Assert.Single(placed);
        Assert.InRange(budget.Evaluations, 2, 200);
    }

    [Fact]
    public void FourFiguresAndDoujinPlanStaysBoundedInAllocationAndPreservesFourVisibleBoxes()
    {
        CounterItemSpec[] basket =
        [
            Box(0, 0.220f, 0.180f, 0.320f),
            Box(1, 0.220f, 0.180f, 0.320f),
            Box(2, 0.220f, 0.180f, 0.320f),
            Box(3, 0.220f, 0.180f, 0.320f),
            new(4, CounterItemKind.FlatBase, 0.1844f, 0.2590f, 0.004f),
        ];
        _ = CounterLayoutPlanner.PlanUnscanned(basket, Counter);

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(basket, Counter);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        Assert.Equal(4, plan.Count);
        Assert.All(plan, static p => Assert.True(Counter.Contains(p.Footprint)));
        Assert.Empty(Intersections(plan));
        Assert.True(
            allocatedBytes < 512 * 1024,
            $"Expected < 512 KB allocation, observed {allocatedBytes:N0} B."
        );
    }

    [Fact]
    public void EightItemMixedBasketPlansAllEightItemsWithinAllocationBudget()
    {
        CounterItemSpec[] basket =
        [
            Box(0, 0.220f, 0.180f, 0.320f),
            Box(1, 0.210f, 0.060f, 0.300f),
            TcgBox(2),
            new(3, CounterItemKind.FlatBase, 0.1844f, 0.2590f, 0.004f),
            Flat(4, 0.128f, 0.182f, 0.016f),
            Flat(5, 0.078f, 0.178f, 0.020f),
            CounterItemSpec.RolledTapestry(6),
            CounterItemSpec.RolledTapestry(7),
        ];
        _ = CounterLayoutPlanner.PlanUnscanned(basket, Counter);

        long beforeBytes = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(basket, Counter);
        long allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - beforeBytes;

        Assert.Equal(basket.Length, plan.Count);
        Assert.All(plan, static p => Assert.True(Counter.Contains(p.Footprint)));
        Assert.Empty(Intersections(plan));
        Assert.True(
            allocatedBytes < 512 * 1024,
            $"Expected < 512 KB allocation, observed {allocatedBytes:N0} B."
        );
    }
}
