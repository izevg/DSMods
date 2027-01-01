using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.CounterGoodsLayout.CounterSceneFixtures;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

public sealed class CounterClearanceTests
{
    [Fact]
    public void FullMixedBasketUnscannedClearsEveryMainTillPropAndStaysInsideTabletopInset()
    {
        CounterSurface surface = MainTillSurface();
        CounterItemSpec[] basket = FullMixedBasket();

        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(basket, surface);
        OracleAudit audit = AuditPlacements(plan, basket, surface);

        Assert.Equal(basket.Length, plan.Count);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportCount);
        Assert.Equal(0, audit.ItemOverlaps);
        Assert.True(
            audit.WorstPropSeparationMeters
                >= CounterSurface.DefaultLateralClearanceMeters - 0.0005f,
            $"Expected >= 8mm prop clearance, observed {audit.WorstPropSeparationMeters * 1000f:F2} mm."
        );
    }

    [Fact]
    public void FullMixedBasketIncrementalBaggingClearsEveryMainTillPropAndUnscannedPile()
    {
        CounterSurface surface = MainTillSurface();
        CounterItemSpec[] basket = FullMixedBasket();
        var packer = new BaggingZonePacker(surface);

        BaggingReplayAudit audit = ReplayFullSaleOnSurface(basket, surface, packer);

        Assert.Equal(basket.Length, audit.PlacedCount);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportCount);
        Assert.Equal(0, audit.ItemOverlaps);
        Assert.True(
            audit.WorstPropSeparationMeters
                >= CounterSurface.DefaultLateralClearanceMeters - 0.0005f,
            $"Expected >= 8mm prop clearance during bagging, observed {audit.WorstPropSeparationMeters * 1000f:F2} mm."
        );
    }

    [Fact]
    public void UprightBoxesKeepAllFourRotatedCornersInsideTabletopInsetAndClearCustomerEquipment()
    {
        CounterSurface surface = MainTillSurface();
        CounterItemSpec[] uprights =
        [
            new(0, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(1, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
            new(2, CounterItemKind.UprightBox, 0.210f, 0.060f, 0.300f),
            new(3, CounterItemKind.UprightBox, 0.158f, 0.084f, 0.096f, CanStandOnEnd: true),
        ];

        IReadOnlyList<CounterPlacement> plan = CounterLayoutPlanner.PlanUnscanned(
            uprights,
            surface
        );
        OracleAudit audit = AuditPlacements(plan, uprights, surface);

        Assert.Equal(uprights.Length, plan.Count);
        Assert.Equal(0, audit.PropOverlaps);
        Assert.Equal(0, audit.OutOfSupportCount);
        Assert.Equal(0, audit.ItemOverlaps);
        Assert.All(plan, static box => Assert.InRange(MathF.Abs(box.YawDeg), 0f, 1.5f));
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct BaggingReplayAudit(
        int PlacedCount,
        int PropOverlaps,
        int OutOfSupportCount,
        int ItemOverlaps,
        float WorstPropSeparationMeters
    );

    private static CounterItemSpec[] FullMixedBasket() =>
        [
            new(0, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.016f),
            new(1, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.016f),
            new(2, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.016f),
            new(3, CounterItemKind.FlatStackable, 0.128f, 0.182f, 0.016f),
            new(4, CounterItemKind.FlatBase, 0.1824f, 0.2570f, 0.004f),
            new(5, CounterItemKind.FlatBase, 0.1824f, 0.2570f, 0.004f),
            new(6, CounterItemKind.FlatBase, 0.1844f, 0.2590f, 0.008f),
            new(7, CounterItemKind.UprightBox, 0.220f, 0.180f, 0.320f),
            new(8, CounterItemKind.UprightBox, 0.300f, 0.070f, 0.420f),
            new(9, CounterItemKind.UprightBox, 0.210f, 0.060f, 0.300f),
            new(10, CounterItemKind.UprightBox, 0.158f, 0.084f, 0.096f, CanStandOnEnd: true),
            new(11, CounterItemKind.FlatStackable, 0.080f, 0.120f, 0.020f),
            CounterItemSpec.RolledTapestry(12),
        ];

    private static BaggingReplayAudit ReplayFullSaleOnSurface(
        CounterItemSpec[] basket,
        CounterSurface surface,
        BaggingZonePacker packer
    )
    {
        var scanned = new Dictionary<int, CounterPlacement>();
        for (int i = 0; i < basket.Length; i++)
        {
            int pendingLarge = basket
                .Skip(i + 1)
                .Count(static item => item.Kind == CounterItemKind.FlatBase);
            if (packer.TryPlace(basket[i], out CounterPlacement slot, out var lifted, pendingLarge))
            {
                scanned[basket[i].LineIndex] = slot;
                foreach (CounterPlacement moved in lifted)
                {
                    scanned[moved.LineIndex] = moved;
                }
            }
        }

        OracleAudit audit = AuditPlacements(scanned.Values.ToArray(), basket, surface);
        return new BaggingReplayAudit(
            scanned.Count,
            audit.PropOverlaps,
            audit.OutOfSupportCount,
            audit.ItemOverlaps,
            audit.WorstPropSeparationMeters
        );
    }
}
