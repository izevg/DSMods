using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterSceneFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterSceneTests
{
    [Fact]
    public void ManagedAllPropsSurfaceStagesAllEightSmokeBasketItemsWithDoujinInCentralBasin()
    {
        CounterSurface surface = ManagedFullPropsSurface();
        CounterItemSpec[] basket =
        [
            new(0, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(1, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
            new(2, CounterItemKind.UprightBox, 0.210f, 0.060f, 0.300f),
            new(3, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.0193f),
            new(4, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.0193f),
            new(5, CounterItemKind.FlatBase, 0.1824f, 0.2570f, 0.004f),
            new(6, CounterItemKind.FlatBase, 0.1824f, 0.2570f, 0.004f),
            CounterItemSpec.RolledTapestry(7),
        ];

        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(basket, surface);
        OracleAudit audit = AuditPlacements(plan, basket, surface);
        CounterPlacement doujin = Assert.Single(plan, static p => p.LineIndex == 5);

        Assert.Equal(basket.Length, plan.Count);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportCount);
        Assert.Equal(0, audit.ItemOverlaps);
        Assert.True(
            doujin.CenterX > 0.25f,
            $"Expected Doujin staged in central workspace near goods anchor, observed CenterX={doujin.CenterX:F4}."
        );
    }

    [Fact]
    public void TwoFiguresAndTwoDakimakuraPacksFitAllFourWithinStrictWorkBudgetAndTimeLimit()
    {
        CounterSurface surface = ManagedFullPropsSurface();
        CounterItemSpec[] basket =
        [
            new(0, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(1, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(2, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
            new(3, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
        ];
        _ = CounterLayoutPlanner.PlanUnscanned(basket, surface);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(
            basket,
            surface,
            out CounterLayoutPlanMetrics metrics
        );
        sw.Stop();
        OracleAudit audit = AuditPlacements(plan, basket, surface);

        Assert.Equal(4, plan.Count);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportCount);
        Assert.Equal(0, audit.ItemOverlaps);
        Assert.True(
            metrics.Evaluations <= CounterLayoutPlanner.MaxSoftSearchWorkUnits,
            $"Expected <= {CounterLayoutPlanner.MaxSoftSearchWorkUnits} evaluations, observed {metrics.Evaluations}."
        );
        Assert.True(
            sw.Elapsed.TotalMilliseconds < 15.0,
            $"Expected < 15 ms for 2x Figure + 2x DakimakuraPack, observed {sw.Elapsed.TotalMilliseconds:F2} ms ({metrics.Evaluations} evals)."
        );
    }

    [Fact]
    public void EightBoxOverflowBasketRespectsWorkLimitAndRetainsBestSafePartialLayout()
    {
        CounterSurface surface = ManagedFullPropsSurface();
        CounterItemSpec[] basket =
        [
            new(0, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(1, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(2, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(3, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(4, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(5, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(6, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
            new(7, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
        ];
        _ = CounterLayoutPlanner.PlanUnscanned(basket, surface);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(
            basket,
            surface,
            out CounterLayoutPlanMetrics metrics
        );
        sw.Stop();
        OracleAudit audit = AuditPlacements(plan, basket, surface);

        Assert.True(plan.Count >= 3, $"Expected >= 3 retained safe boxes, observed {plan.Count}.");
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportCount);
        Assert.Equal(0, audit.ItemOverlaps);
        Assert.True(
            metrics.Evaluations <= CounterLayoutPlanner.MaxSoftSearchWorkUnits,
            $"Expected <= {CounterLayoutPlanner.MaxSoftSearchWorkUnits} evaluations, observed {metrics.Evaluations}."
        );
        Assert.True(
            sw.Elapsed.TotalMilliseconds < 15.0,
            $"Expected < 15 ms for 8-box overflow, observed {sw.Elapsed.TotalMilliseconds:F2} ms."
        );
    }
}
