using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static class CounterStackSettle
{
    public static CounterPlacement InColumn(
        CounterPlacement item,
        IReadOnlyList<CounterPlacement> keptBelow
    ) => InColumn(item, keptBelow, fixedBelow: null);

    public static CounterPlacement InColumn(
        CounterPlacement item,
        IReadOnlyList<CounterPlacement> keptBelow,
        IReadOnlyList<CounterPlacement>? fixedBelow
    )
    {
        if (item.Upright || item.BaseUp <= 0.0005f)
        {
            return item;
        }

        float support = FindSupport(item, keptBelow, 0f);
        if (fixedBelow is not null)
        {
            support = FindSupport(item, fixedBelow, support);
        }

        return item.BaseUp - support > 0.0005f ? item.AtBase(support) : item;
    }

    public static bool Supports(CounterPlacement item, CounterPlacement below) =>
        IsBelowInColumn(item, below) && below.TopUp >= item.BaseUp - 0.001001f;

    private static float FindSupport(
        CounterPlacement item,
        IReadOnlyList<CounterPlacement> placements,
        float support
    )
    {
        for (int i = 0; i < placements.Count; i++)
        {
            CounterPlacement below = placements[i];
            if (below.TopUp > support && IsBelowInColumn(item, below))
            {
                support = below.TopUp;
            }
        }

        return support;
    }

    private static bool IsBelowInColumn(CounterPlacement item, CounterPlacement below) =>
        item.LineIndex != below.LineIndex
        && !below.Upright
        && below.TopUp <= item.BaseUp + 0.001f
        && item.Footprint.Intersects(below.Footprint, 0f);
}
