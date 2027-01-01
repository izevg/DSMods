using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterLayoutPlanner
{
    private const int IncrementalWorkUnits = 2048;

    /// <summary>
    /// Places only pending/displaced items while keeping already-legal unscanned items stationary.
    /// Returns only the newly placed pending items.
    /// </summary>
    public static IReadOnlyList<CounterPlacement> PlanIncrementalUnscanned(
        IReadOnlyList<CounterPlacement> keptPlacements,
        IReadOnlyList<CounterItemSpec> keptSpecs,
        IReadOnlyList<CounterItemSpec> pendingItems,
        CounterSurface surface,
        IReadOnlyList<CounterPlacement>? reservedObstacles = null,
        bool preferGoodsSide = true
    ) =>
        PlanIncrementalUnscanned(
            keptPlacements,
            keptSpecs,
            pendingItems,
            surface,
            reservedObstacles,
            preferGoodsSide,
            shared: null
        );

    public static IReadOnlyList<CounterPlacement> PlanIncrementalUnscanned(
        IReadOnlyList<CounterPlacement> keptPlacements,
        IReadOnlyList<CounterItemSpec> keptSpecs,
        IReadOnlyList<CounterItemSpec> pendingItems,
        CounterSurface surface,
        IReadOnlyList<CounterPlacement>? reservedObstacles,
        bool preferGoodsSide,
        CounterScanBudget? shared
    )
    {
        if (shared?.Exhausted == true)
        {
            return [];
        }

        CounterItemSpec[] orderedPending = OrderPhysicalItems(pendingItems, surface.UseSoftAnchors);
        if (orderedPending.Length == 0)
        {
            return [];
        }

        var packing = new CounterPackingSurface(
            surface,
            frontFlats: true,
            stackGap: 0f,
            preferGoodsSide: preferGoodsSide,
            externalObstacles: reservedObstacles,
            keepFlatsVisible: true
        );
        int keptCount = Math.Min(keptPlacements.Count, keptSpecs.Count);
        for (int i = 0; i < keptCount; i++)
        {
            packing.Push(keptSpecs[i], keptPlacements[i]);
        }

        var budget = new CounterSearchBudget(IncrementalWorkUnits, shared);
        var newlyPlaced = new List<CounterPlacement>(orderedPending.Length);
        for (int i = 0; i < orderedPending.Length && !budget.Exhausted; i++)
        {
            if (packing.TryPlace(orderedPending[i], out CounterPlacement placed, ref budget))
            {
                newlyPlaced.Add(placed);
            }
        }

        return newlyPlaced;
    }

    /// <summary>Tests whether each reserved item can be revealed individually.</summary>
    public static bool CanRevealIndividually(
        IReadOnlyList<CounterItemSpec> items,
        CounterSurface surface,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterScanBudget? shared
    )
    {
        var packing = new CounterPackingSurface(
            surface,
            externalObstacles: obstacles,
            keepFlatsVisible: true
        );
        foreach (CounterItemSpec item in items)
        {
            var budget = new CounterSearchBudget(IncrementalWorkUnits, shared);
            if (!packing.HasRevealPosition(item, ref budget))
            {
                return false;
            }
        }

        return true;
    }
}
