using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

internal sealed partial class CounterPackingSurface
{
    private Slot? FindStack(CounterItemSpec item, bool tidy, ref CounterSearchBudget budget)
    {
        if (item.Kind == CounterItemKind.UprightBox || budget.Exhausted)
        {
            return null;
        }

        CollectSupports(item.Kind);
        for (int i = 0; i < _supports.Count && !budget.Exhausted; i++)
        {
            CounterPlacement support = _supports[i];
            bool found = IsFlat(item.Kind)
                ? TryFlatStackPosition(item, support, tidy, ref budget, out CounterPlacement slot)
                : TryRollStackPosition(item, support, tidy, ref budget, out slot);
            if (found)
            {
                return new Slot(item.Kind, slot, support.LineIndex);
            }
        }

        return null;
    }

    private void CollectSupports(CounterItemKind itemKind)
    {
        _supports.Clear();
        for (int i = 0; i < _slots.Count; i++)
        {
            Slot slot = _slots[i];
            if (CanSupport(slot.Kind, itemKind))
            {
                _supports.Add(slot.Placement);
            }
        }

        _supports.Sort(
            static (a, b) =>
            {
                int byArea = (b.FootprintW * b.FootprintD).CompareTo(a.FootprintW * a.FootprintD);
                return byArea != 0 ? byArea : b.TopUp.CompareTo(a.TopUp);
            }
        );
    }

    private bool TryFlatStackPosition(
        CounterItemSpec item,
        CounterPlacement support,
        bool tidy,
        ref CounterSearchBudget budget,
        out CounterPlacement found
    )
    {
        Span<float> yaws = [support.YawDeg, support.YawDeg + 90f];
        for (int i = 0; i < yaws.Length && !budget.Exhausted; i++)
        {
            CounterPlacement center = At(
                item,
                support.CenterX,
                support.CenterY,
                StackBaseUp(support),
                yaws[i]
            );
            float x = (support.FootprintW - center.FootprintW) / 2f;
            float y = (support.FootprintD - center.FootprintD) / 2f;
            Span<CounterPlacement> candidates =
            [
                center,
                CenterOverSupport(center),
                center.AtCenter(center.CenterX - x, center.CenterY),
                center.AtCenter(center.CenterX + x, center.CenterY),
                center.AtCenter(center.CenterX, center.CenterY - y),
                center.AtCenter(center.CenterX, center.CenterY + y),
                center.AtCenter(center.CenterX - x, center.CenterY - y),
                center.AtCenter(center.CenterX + x, center.CenterY - y),
                center.AtCenter(center.CenterX - x, center.CenterY + y),
                center.AtCenter(center.CenterX + x, center.CenterY + y),
            ];
            for (int c = 0; c < candidates.Length; c++)
            {
                if (!budget.TryConsume())
                {
                    found = default;
                    return false;
                }

                CounterPlacement candidate = candidates[c];
                if (
                    FitsSupport(candidate, support, item.Kind, tidy)
                    && CanPlace(candidate, item.Kind)
                )
                {
                    found = candidate;
                    return true;
                }
            }
        }

        found = default;
        return false;
    }

    private bool TryRollStackPosition(
        CounterItemSpec item,
        CounterPlacement support,
        bool tidy,
        ref CounterSearchBudget budget,
        out CounterPlacement found
    )
    {
        bool across = support.FootprintW >= support.FootprintD;
        float yaw = across ? 90f : 0f;
        CounterPlacement middle = At(
            item,
            support.CenterX,
            support.CenterY,
            StackBaseUp(support),
            yaw
        );
        CollectRollTransverseCenters(middle, support.Footprint, across);
        float length = across ? support.FootprintW : support.FootprintD;
        float slide = MathF.Abs(item.Depth - length) / 2f;
        Span<float> offsets = [0f, slide, -slide];
        for (int oi = 0; oi < offsets.Length; oi++)
        {
            float longitudinal = (across ? middle.CenterX : middle.CenterY) + offsets[oi];
            for (int ti = 0; ti < _transverse.Count; ti++)
            {
                if (!budget.TryConsume())
                {
                    found = default;
                    return false;
                }

                float transverse = _transverse[ti];
                CounterPlacement positioned = across
                    ? middle.AtCenter(longitudinal, transverse)
                    : middle.AtCenter(transverse, longitudinal);
                CounterPlacement candidate = CenterOverSupport(positioned);
                if (
                    FitsSupport(candidate, support, item.Kind, tidy)
                    && CanPlace(candidate, item.Kind)
                )
                {
                    found = candidate;
                    return true;
                }
            }
        }

        found = default;
        return false;
    }

    private void CollectRollTransverseCenters(
        CounterPlacement middle,
        CounterZoneBounds supportEdges,
        bool across
    )
    {
        _transverse.Clear();
        float half = (across ? middle.FootprintD : middle.FootprintW) / 2f;
        float minEdge = across ? supportEdges.MinY : supportEdges.MinX;
        float maxEdge = across ? supportEdges.MaxY : supportEdges.MaxX;
        float center = across ? middle.CenterY : middle.CenterX;
        AddUnique(_transverse, minEdge + half);
        AddUnique(_transverse, maxEdge - half);
        AddUnique(_transverse, center);

        float offset = half + MathF.Max(Gap, _surface.LateralClearance) + Margin;
        for (int i = 0; i < _slots.Count; i++)
        {
            AddTransverseEdges(_slots[i].Placement.Footprint, across, offset);
        }

        if (_externalObstacles is not null)
        {
            for (int i = 0; i < _externalObstacles.Count; i++)
            {
                AddTransverseEdges(_externalObstacles[i].Footprint, across, offset);
            }
        }

        _obstacles.Clear();
        _surface.CollectObstaclesInHeightBand(middle.BaseUp, middle.TopUp, _obstacles);
        for (int i = 0; i < _obstacles.Count; i++)
        {
            AddTransverseEdges(_obstacles[i], across, offset);
        }
    }

    private void AddTransverseEdges(CounterZoneBounds rect, bool across, float offset)
    {
        float low = (across ? rect.MinY : rect.MinX) - offset;
        float high = (across ? rect.MaxY : rect.MaxX) + offset;
        AddUnique(_transverse, high);
        AddUnique(_transverse, low);
    }

    private static void AddUnique(List<float> values, float candidate)
    {
        for (int i = 0; i < values.Count; i++)
        {
            if (MathF.Abs(values[i] - candidate) <= 1e-5f)
            {
                return;
            }
        }

        values.Add(candidate);
    }

    private CounterPlacement CenterOverSupport(CounterPlacement placement)
    {
        CounterZoneBounds zone = _surface.SupportBounds;
        float w = placement.FootprintW / 2f + Margin;
        float d = placement.FootprintD / 2f + Margin;
        return placement.AtCenter(
            MathF.Max(zone.MinX + w, MathF.Min(zone.MaxX - w, placement.CenterX)),
            MathF.Max(zone.MinY + d, MathF.Min(zone.MaxY - d, placement.CenterY))
        );
    }

    private static bool FitsSupport(
        CounterPlacement candidate,
        CounterPlacement support,
        CounterItemKind kind,
        bool tidy
    )
    {
        float w = candidate.FootprintW - support.FootprintW;
        float d = candidate.FootprintD - support.FootprintD;
        if (tidy)
        {
            return Math.Abs(w) <= MatchingSizeTolerance
                && Math.Abs(d) <= MatchingSizeTolerance
                && candidate.TopUp <= TidyHeight;
        }

        float overhang = kind switch
        {
            CounterItemKind.RolledScroll => 0.09f,
            CounterItemKind.FlatBase => MathF.Min(
                MatchingSizeTolerance,
                MathF.Min(support.FootprintW, support.FootprintD) * 0.05f
            ),
            _ => Margin,
        };
        return w <= overhang
            && d <= overhang
            && MathF.Abs(candidate.CenterX - support.CenterX) * 2f <= MathF.Abs(w) + Margin
            && MathF.Abs(candidate.CenterY - support.CenterY) * 2f <= MathF.Abs(d) + Margin;
    }

    private bool CanPlaceFloor(CounterPlacement placement, CounterItemKind kind)
    {
        CounterZoneBounds foot = placement.Footprint;
        if (!_surface.SupportBounds.Contains(foot))
        {
            return false;
        }

        float propGap = _surface.LateralClearance;
        for (int i = 0; i < _propObstacles.Count; i++)
        {
            if (foot.Intersects(_propObstacles[i], propGap))
            {
                return false;
            }
        }

        for (int i = 0; i < _itemObstacles.Count; i++)
        {
            if (foot.Intersects(_itemObstacles[i], Gap))
            {
                return false;
            }
        }

        return CanSeePlacement(placement, kind);
    }

    private bool CanPlace(CounterPlacement placement, CounterItemKind kind)
    {
        if (!_surface.IsPlacementValid(placement) || !CanSeePlacement(placement, kind))
        {
            return false;
        }

        for (int i = 0; i < _slots.Count; i++)
        {
            if (Collides(placement, _slots[i].Placement))
            {
                return false;
            }
        }

        return !CollidesWithExternal(placement);
    }

    private bool CanSeePlacement(CounterPlacement placement, CounterItemKind kind)
    {
        if (!_keepFlatsVisible)
        {
            return true;
        }

        if (kind == CounterItemKind.UprightBox)
        {
            return PreservesFlatVisibility(placement);
        }

        if (!IsFlat(kind))
        {
            return true;
        }

        if (!_surface.IsVisibleFromClerk(placement))
        {
            return false;
        }

        for (int i = 0; i < _slots.Count; i++)
        {
            CounterPlacement blocker = _slots[i].Placement;
            if (
                blocker.Upright
                && CounterSurface.BlocksClerkView(placement, blocker.Footprint, blocker.TopUp)
            )
            {
                return false;
            }
        }

        for (int i = 0; i < (_externalObstacles?.Count ?? 0); i++)
        {
            CounterPlacement blocker = _externalObstacles![i];
            if (
                blocker.Upright
                && CounterSurface.BlocksClerkView(placement, blocker.Footprint, blocker.TopUp)
            )
            {
                return false;
            }
        }

        return true;
    }

    private bool PreservesFlatVisibility(CounterPlacement blocker)
    {
        for (int i = 0; i < _slots.Count; i++)
        {
            Slot existing = _slots[i];
            if (
                IsFlat(existing.Kind)
                && CounterSurface.BlocksClerkView(
                    existing.Placement,
                    blocker.Footprint,
                    blocker.TopUp
                )
            )
            {
                return false;
            }
        }

        return true;
    }

    private bool CollidesWithExternal(CounterPlacement placement)
    {
        if (_externalObstacles is null)
        {
            return false;
        }

        for (int i = 0; i < _externalObstacles.Count; i++)
        {
            if (Collides(placement, _externalObstacles[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Collides(CounterPlacement a, CounterPlacement b) =>
        (a.Upright || b.Upright || (a.TopUp > b.BaseUp && b.TopUp > a.BaseUp))
        && a.Footprint.Intersects(b.Footprint, Gap);

    private static bool IsFlat(CounterItemKind kind) =>
        kind is CounterItemKind.FlatBase or CounterItemKind.FlatStackable;

    private static bool CanSupport(CounterItemKind support, CounterItemKind item) =>
        IsFlat(support)
        && (item != CounterItemKind.FlatBase || support == CounterItemKind.FlatBase);

    private float StackBaseUp(CounterPlacement support) => support.TopUp + _stackGap;
}
