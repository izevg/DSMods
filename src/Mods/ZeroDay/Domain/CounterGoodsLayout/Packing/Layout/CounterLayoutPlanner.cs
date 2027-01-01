using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterLayoutPlanMetrics(int Evaluations, bool BudgetExhausted)
{
    public int Evaluations { get; } = Evaluations;

    public bool BudgetExhausted { get; } = BudgetExhausted;
}

public static partial class CounterLayoutPlanner
{
    // Strict shared work limit across all placement evaluations (candidates, feasibility, stacking, fallback).
    public const int MaxSoftSearchWorkUnits = 12000;

    public const int MaxLegacySearchWorkUnits = 32768;

    private const int GreedyReserveWorkUnits = 768;

    /// <summary>Returns the visible placements in packing order. Lines without a safe slot are omitted.</summary>
    public static IReadOnlyList<CounterPlacement> PlanUnscanned(
        IReadOnlyList<CounterItemSpec> items,
        CounterZoneBounds zone
    ) => PlanUnscanned(items, CounterSurface.FromZone(zone), reservedObstacles: null);

    /// <summary>Returns prop-free, edge-safe visible placements on the measured counter surface.</summary>
    public static IReadOnlyList<CounterPlacement> PlanUnscanned(
        IReadOnlyList<CounterItemSpec> items,
        CounterSurface surface,
        IReadOnlyList<CounterPlacement>? reservedObstacles = null,
        bool preferGoodsSide = true
    ) => PlanUnscanned(items, surface, out _, reservedObstacles, preferGoodsSide);

    /// <summary>Returns visible placements along with actual work-unit evaluation metrics.</summary>
    public static IReadOnlyList<CounterPlacement> PlanUnscanned(
        IReadOnlyList<CounterItemSpec> items,
        CounterSurface surface,
        out CounterLayoutPlanMetrics metrics,
        IReadOnlyList<CounterPlacement>? reservedObstacles = null,
        bool preferGoodsSide = true
    ) =>
        PlanUnscanned(
            items,
            surface,
            out metrics,
            reservedObstacles,
            preferGoodsSide,
            shared: null
        );

    public static IReadOnlyList<CounterPlacement> PlanUnscanned(
        IReadOnlyList<CounterItemSpec> items,
        CounterSurface surface,
        out CounterLayoutPlanMetrics metrics,
        IReadOnlyList<CounterPlacement>? reservedObstacles,
        bool preferGoodsSide,
        CounterScanBudget? shared
    )
    {
        if (shared?.Exhausted == true)
        {
            metrics = new CounterLayoutPlanMetrics(0, BudgetExhausted: true);
            return [];
        }

        CounterItemSpec[] ordered = OrderPhysicalItems(items, surface.UseSoftAnchors);
        if (ordered.Length == 0)
        {
            metrics = new CounterLayoutPlanMetrics(0, BudgetExhausted: false);
            return [];
        }

        int totalLimit = surface.UseSoftAnchors ? MaxSoftSearchWorkUnits : MaxLegacySearchWorkUnits;
        int searchLimit = Math.Max(256, totalLimit - GreedyReserveWorkUnits);
        var budget = new CounterSearchBudget(searchLimit, shared);
        var packing = new CounterPackingSurface(
            surface,
            frontFlats: true,
            stackGap: 0f,
            preferGoodsSide: preferGoodsSide,
            externalObstacles: reservedObstacles,
            keepFlatsVisible: true
        );

        var bestPartial = new BestPartialLayout();
        if (
            TryPlanLayered(
                packing,
                ordered,
                surface.SupportBounds,
                ref budget,
                bestPartial,
                out bool foundationImpossible
            )
        )
        {
            metrics = new CounterLayoutPlanMetrics(budget.Evaluations, budget.Exhausted);
            return packing.GetPlacements();
        }

        CounterItemSpec[] foundation = FindFoundation(
            packing,
            ordered,
            surface.SupportBounds,
            ref budget,
            bestPartial,
            foundationImpossible
        );

        if (packing.Count == 0 && bestPartial.Count > 0)
        {
            bestPartial.RestoreInto(packing);
        }

        budget.AddReserve(GreedyReserveWorkUnits);
        PlaceRemainingGreedily(packing, ordered, foundation, ref budget);
        metrics = new CounterLayoutPlanMetrics(budget.Evaluations, budget.Exhausted);
        return packing.GetPlacements();
    }

    private static void PlaceRemainingGreedily(
        CounterPackingSurface packing,
        CounterItemSpec[] ordered,
        CounterItemSpec[] foundation,
        ref CounterSearchBudget budget
    )
    {
        var placedLines = new HashSet<int>(Math.Max(foundation.Length, packing.Count));
        for (int i = 0; i < packing.Count; i++)
        {
            placedLines.Add(packing.PlacementAt(i).LineIndex);
        }

        for (int i = 0; i < ordered.Length && !budget.Exhausted; i++)
        {
            if (!placedLines.Contains(ordered[i].LineIndex))
            {
                packing.TryPlace(ordered[i], out _, ref budget);
            }
        }
    }

    private static CounterItemSpec[] OrderPhysicalItems(
        IReadOnlyList<CounterItemSpec> items,
        bool preferFootprintArea
    )
    {
        int validCount = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].HasPhysicalDimensions)
            {
                validCount++;
            }
        }

        if (validCount == 0)
        {
            return [];
        }

        var ordered = new CounterItemSpec[validCount];
        int write = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].HasPhysicalDimensions)
            {
                ordered[write++] = items[i];
            }
        }

        Array.Sort(
            ordered,
            preferFootprintArea ? CompareItemsByFootprint : CompareItemsByLegacyHeight
        );
        return ordered;
    }

    private static int CompareItemsByFootprint(CounterItemSpec a, CounterItemSpec b)
    {
        int byKind = a.Kind.CompareTo(b.Kind);
        if (byKind != 0)
        {
            return byKind;
        }

        // Pack larger floor footprints first on measured surfaces so slim tall boxes do not fragment wide pockets.
        int byArea = (b.Width * b.Depth).CompareTo(a.Width * a.Depth);
        if (byArea != 0)
        {
            return byArea;
        }

        int byHeight = b.Height.CompareTo(a.Height);
        if (byHeight != 0)
        {
            return byHeight;
        }

        int byWidth = b.Width.CompareTo(a.Width);
        return byWidth != 0 ? byWidth : a.LineIndex.CompareTo(b.LineIndex);
    }

    private static int CompareItemsByLegacyHeight(CounterItemSpec a, CounterItemSpec b)
    {
        int byKind = a.Kind.CompareTo(b.Kind);
        if (byKind != 0)
        {
            return byKind;
        }

        float sizeA = a.Kind == CounterItemKind.UprightBox ? a.Height : a.Width * a.Depth;
        float sizeB = b.Kind == CounterItemKind.UprightBox ? b.Height : b.Width * b.Depth;
        int bySize = sizeB.CompareTo(sizeA);
        if (bySize != 0)
        {
            return bySize;
        }

        int byWidth = b.Width.CompareTo(a.Width);
        return byWidth != 0 ? byWidth : a.LineIndex.CompareTo(b.LineIndex);
    }
}
