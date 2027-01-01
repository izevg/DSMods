using System;
using System.Collections.Generic;
using System.Linq;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Xunit;

namespace DojinshiShop.ZeroDay.Tests.CounterGoodsLayout;

internal static class CounterPackingFixtures
{
    internal static readonly CounterZoneBounds Counter = CounterZoneBounds.Unscanned;

    internal static CounterItemSpec TcgBox(int line) =>
        new(line, CounterItemKind.UprightBox, 0.158f, 0.084f, 0.096f, CanStandOnEnd: true);

    internal static CounterItemSpec Box(int line, float w, float d, float h) =>
        new(line, CounterItemKind.UprightBox, w, d, h);

    internal static CounterItemSpec Flat(int line, float w, float d, float h) =>
        new(line, CounterItemKind.FlatStackable, w, d, h);

    internal static CounterItemSpec Base(int line, float height) =>
        new(line, CounterItemKind.FlatBase, 0.182f, 0.257f, height);

    internal static IEnumerable<(int First, int Second)> Intersections(
        IReadOnlyList<CounterPlacement> items
    ) =>
        from first in items
        from second in items
        where
            first.LineIndex < second.LineIndex
            && first.TopUp > second.BaseUp
            && second.TopUp > first.BaseUp
            && Overlap2D(first.Footprint, second.Footprint)
        select (first.LineIndex, second.LineIndex);

    internal static bool Overlap2D(CounterZoneBounds a, CounterZoneBounds b) =>
        Math.Min(a.MaxX, b.MaxX) > Math.Max(a.MinX, b.MinX)
        && Math.Min(a.MaxY, b.MaxY) > Math.Max(a.MinY, b.MinY);
}
