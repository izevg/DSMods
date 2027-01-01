using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterLayoutPlanner
{
    private const int MaxLayeredStackLeaves = 8;

    private sealed class BestPartialLayout
    {
        private CounterItemSpec[] _specs = [];
        private CounterPlacement[] _placements = [];

        internal int Count => _placements.Length;

        internal void Consider(CounterPackingSurface surface, CounterItemSpec[] items)
        {
            int count = surface.Count;
            if (count <= _placements.Length)
            {
                return;
            }

            _specs = new CounterItemSpec[count];
            _placements = new CounterPlacement[count];
            for (int i = 0; i < count; i++)
            {
                _specs[i] = items[i];
                _placements[i] = surface.PlacementAt(i);
            }
        }

        internal void RestoreInto(CounterPackingSurface surface)
        {
            surface.ClearSlots();
            for (int i = 0; i < _placements.Length; i++)
            {
                surface.Push(_specs[i], _placements[i]);
            }
        }
    }

    private static bool TryPlanLayered(
        CounterPackingSurface surface,
        CounterItemSpec[] items,
        CounterZoneBounds zone,
        ref CounterSearchBudget budget,
        BestPartialLayout bestPartial,
        out bool foundationImpossible
    )
    {
        foundationImpossible = false;
        int bases = Array.FindIndex(items, static item => item.Kind == CounterItemKind.FlatBase);
        if (bases < 0)
        {
            return false;
        }

        CounterItemSpec[] foundation = surface.Surface.UseSoftAnchors
            ? Prepend(items[bases], Slice(items, 0, bases))
            : Slice(items, 0, bases + 1);
        if (!FitsFloorArea(foundation, zone))
        {
            foundationImpossible = true;
            return false;
        }

        CounterItemSpec[] upper = Slice(items, bases + 1, items.Length - (bases + 1));
        CounterItemSpec[]? rollsFirst = BuildDistinctRollsFirst(upper);
        bool sawFloorLayout = false;
        int stackLeavesLeft = MaxLayeredStackLeaves;
        bool succeeded = TryPlanFloor(
            surface,
            foundation,
            ref budget,
            bestPartial,
            (ref CounterSearchBudget remaining) =>
            {
                sawFloorLayout = true;
                if (upper.Length == 0)
                {
                    return true;
                }

                if (stackLeavesLeft-- <= 0)
                {
                    return false;
                }

                return TryStackAll(surface, upper, ref remaining)
                    || (rollsFirst is not null && TryStackAll(surface, rollsFirst, ref remaining));
            },
            () => stackLeavesLeft <= 0
        );
        if (!succeeded && !sawFloorLayout && !budget.Exhausted)
        {
            foundationImpossible = true;
        }

        return succeeded;
    }

    private static CounterItemSpec[]? BuildDistinctRollsFirst(CounterItemSpec[] upper)
    {
        if (upper.Length <= 1)
        {
            return null;
        }

        var rollsFirst = new CounterItemSpec[upper.Length];
        Array.Copy(upper, rollsFirst, upper.Length);
        Array.Sort(
            rollsFirst,
            static (a, b) =>
            {
                int byBucket = RollBucket(a.Kind).CompareTo(RollBucket(b.Kind));
                return byBucket != 0 ? byBucket : CompareItemsByLegacyHeight(a, b);
            }
        );
        for (int i = 0; i < upper.Length; i++)
        {
            if (upper[i].LineIndex != rollsFirst[i].LineIndex)
            {
                return rollsFirst;
            }
        }

        return null;
    }

    private static int RollBucket(CounterItemKind kind) =>
        kind switch
        {
            CounterItemKind.FlatBase => 0,
            CounterItemKind.RolledScroll => 1,
            _ => 2,
        };

    private static bool TryStackAll(
        CounterPackingSurface surface,
        CounterItemSpec[] items,
        ref CounterSearchBudget budget
    )
    {
        int floorCount = surface.Count;
        for (int i = 0; i < items.Length; i++)
        {
            if (!surface.TryStack(items[i], out _, ref budget))
            {
                while (surface.Count > floorCount)
                {
                    surface.Pop();
                }

                return false;
            }
        }

        return true;
    }

    private static CounterItemSpec[] FindFoundation(
        CounterPackingSurface surface,
        CounterItemSpec[] items,
        CounterZoneBounds zone,
        ref CounterSearchBudget budget,
        BestPartialLayout bestPartial,
        bool foundationImpossible
    )
    {
        if (budget.Exhausted)
        {
            return [];
        }

        int boxes = 0;
        while (boxes < items.Length && items[boxes].Kind == CounterItemKind.UprightBox)
        {
            boxes++;
        }

        int flat =
            boxes < items.Length
            && items[boxes].Kind is CounterItemKind.FlatStackable or CounterItemKind.FlatBase
                ? 1
                : 0;
        CounterItemSpec[] baseItems = Slice(items, 0, boxes + flat);
        int firstRoll = Array.FindIndex(
            items,
            static item => item.Kind == CounterItemKind.RolledScroll
        );
        if (firstRoll >= baseItems.Length)
        {
            CounterItemSpec[] withRoll = Append(baseItems, items[firstRoll]);
            if (TryPlanFloorChecked(surface, withRoll, zone, ref budget, bestPartial))
            {
                return withRoll;
            }
        }

        if (
            !foundationImpossible
            && TryPlanFloorChecked(surface, baseItems, zone, ref budget, bestPartial)
        )
        {
            return baseItems;
        }

        if (flat == 1 && boxes > 0 && !budget.Exhausted)
        {
            CounterItemSpec primaryFlat = items[boxes];
            for (int keepBoxes = boxes - 1; keepBoxes >= 0 && !budget.Exhausted; keepBoxes--)
            {
                CounterItemSpec[] subset = Prepend(primaryFlat, Slice(items, 0, keepBoxes));
                if (TryPlanFloorChecked(surface, subset, zone, ref budget, bestPartial))
                {
                    return subset;
                }
            }

            CounterItemSpec[] boxesOnly = Slice(items, 0, boxes);
            if (TryPlanFloorChecked(surface, boxesOnly, zone, ref budget, bestPartial))
            {
                return boxesOnly;
            }
        }

        return [];
    }

    private static CounterItemSpec[] Prepend(CounterItemSpec first, CounterItemSpec[] rest)
    {
        var result = new CounterItemSpec[rest.Length + 1];
        result[0] = first;
        Array.Copy(rest, 0, result, 1, rest.Length);
        return result;
    }

    private static CounterItemSpec[] Slice(CounterItemSpec[] source, int start, int length)
    {
        if (length <= 0)
        {
            return [];
        }

        var result = new CounterItemSpec[length];
        Array.Copy(source, start, result, 0, length);
        return result;
    }

    private static CounterItemSpec[] Append(CounterItemSpec[] source, CounterItemSpec extra)
    {
        var result = new CounterItemSpec[source.Length + 1];
        Array.Copy(source, result, source.Length);
        result[source.Length] = extra;
        return result;
    }

    private static bool TryPlanFloorChecked(
        CounterPackingSurface surface,
        CounterItemSpec[] items,
        CounterZoneBounds zone,
        ref CounterSearchBudget budget,
        BestPartialLayout bestPartial
    ) =>
        items.Length > 0
        && !budget.Exhausted
        && FitsFloorArea(items, zone)
        && TryPlanFloor(surface, items, ref budget, bestPartial, null, null);

    private static bool FitsFloorArea(CounterItemSpec[] items, CounterZoneBounds zone)
    {
        float zoneWidth = zone.MaxX - zone.MinX;
        float zoneDepth = zone.MaxY - zone.MinY;
        float zoneArea = zoneWidth * zoneDepth;
        float requiredArea = 0f;
        for (int i = 0; i < items.Length; i++)
        {
            CounterItemSpec item = items[i];
            bool fitsAlone =
                (item.Width <= zoneWidth && item.Depth <= zoneDepth)
                || (item.Depth <= zoneWidth && item.Width <= zoneDepth);
            if (!fitsAlone)
            {
                return false;
            }

            requiredArea += item.Width * item.Depth;
            if (requiredArea > zoneArea)
            {
                return false;
            }
        }

        return true;
    }

    private delegate bool FloorLeafCheck(ref CounterSearchBudget budget);

    private static bool TryPlanFloor(
        CounterPackingSurface surface,
        CounterItemSpec[] items,
        ref CounterSearchBudget budget,
        BestPartialLayout bestPartial,
        FloorLeafCheck? afterFloor,
        Func<bool>? stopEarly
    )
    {
        int index = surface.Count;
        if (index == items.Length)
        {
            bestPartial.Consider(surface, items);
            return afterFloor is null || afterFloor(ref budget);
        }

        if (budget.Exhausted || stopEarly?.Invoke() == true)
        {
            return false;
        }

        bool breakSymmetry = index > 0 && SameFootprint(items[index - 1], items[index]);
        CounterPlacement prevSame = breakSymmetry ? surface.PlacementAt(index - 1) : default;

        (int start, int count) = surface.CollectFloorCandidates(
            items[index],
            search: items.Length > 1,
            ref budget
        );
        try
        {
            int end = start + count;
            for (int i = start; i < end; i++)
            {
                if (budget.Exhausted || stopEarly?.Invoke() == true)
                {
                    break;
                }

                CounterPlacement candidate = surface.SearchCandidateAt(i);
                if (breakSymmetry && CompareCanonicalPose(candidate, prevSame) < 0)
                {
                    continue;
                }

                surface.Push(items[index], candidate);
                bestPartial.Consider(surface, items);
                if (
                    RemainingItemsCanFit(surface, items, index + 1, ref budget)
                    && TryPlanFloor(surface, items, ref budget, bestPartial, afterFloor, stopEarly)
                )
                {
                    return true;
                }

                surface.Pop();
            }
        }
        finally
        {
            surface.ReleaseSearchCandidates(start);
        }

        return false;
    }

    private static int CompareCanonicalPose(CounterPlacement a, CounterPlacement b)
    {
        int byX = a.CenterX.CompareTo(b.CenterX);
        if (byX != 0)
        {
            return byX;
        }

        int byY = a.CenterY.CompareTo(b.CenterY);
        return byY != 0 ? byY : a.YawDeg.CompareTo(b.YawDeg);
    }

    private static bool RemainingItemsCanFit(
        CounterPackingSurface surface,
        CounterItemSpec[] items,
        int nextIndex,
        ref CounterSearchBudget budget
    )
    {
        for (int j = items.Length - 1; j >= nextIndex; j--)
        {
            if (j < items.Length - 1 && SameFootprint(items[j], items[j + 1]))
            {
                continue;
            }

            if (!surface.HasAnyFloorPosition(items[j], ref budget))
            {
                return false;
            }
        }

        return true;
    }

    private static bool SameFootprint(CounterItemSpec a, CounterItemSpec b) =>
        a.Kind == b.Kind
        && MathF.Abs(a.Width - b.Width) <= 0.0001f
        && MathF.Abs(a.Depth - b.Depth) <= 0.0001f
        && MathF.Abs(a.Height - b.Height) <= 0.0001f;
}
