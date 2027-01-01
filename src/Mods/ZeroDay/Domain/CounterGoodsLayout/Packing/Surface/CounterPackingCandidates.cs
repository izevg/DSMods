using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

internal sealed partial class CounterPackingSurface
{
    internal bool HasAnyFloorPosition(CounterItemSpec item, ref CounterSearchBudget budget)
    {
        if (budget.Exhausted)
        {
            return false;
        }

        bool front = _frontFlats && IsFlat(item.Kind);
        bool square = MathF.Abs(item.Width - item.Depth) <= Margin;
        CollectFloorObstacles(0f, item.Height, item.Kind == CounterItemKind.UprightBox);
        Span<float> yaws = stackalloc float[4];
        int yawCount = FillFloorYaws(yaws, jitter: 0f, square);
        int localLimit = _surface.UseSoftAnchors ? MaxSoftNodeProbes : int.MaxValue;
        for (int i = 0; i < yawCount && !budget.Exhausted && localLimit > 0; i++)
        {
            CounterPlacement template = At(item, 0f, 0f, 0f, yaws[i]);
            if (
                HasAnyFloorPositionForTemplate(
                    template,
                    item.Kind,
                    front,
                    ref budget,
                    ref localLimit
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private bool HasAnyFloorPositionForTemplate(
        CounterPlacement template,
        CounterItemKind kind,
        bool front,
        ref CounterSearchBudget budget,
        ref int localLimit
    )
    {
        FillAxisCandidates(template, kind, front);
        for (int yi = 0; yi < _ys.Count && !budget.Exhausted && localLimit > 0; yi++)
        {
            float y = _ys[yi];
            for (int xi = 0; xi < _xs.Count && localLimit > 0; xi++)
            {
                if (!budget.TryConsume())
                {
                    return false;
                }

                localLimit--;
                if (CanPlaceFloor(template.AtCenter(_xs[xi], y), kind))
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal (int Start, int Count) CollectFloorCandidates(
        CounterItemSpec item,
        bool search,
        ref CounterSearchBudget budget
    )
    {
        int start = _searchBuffer.Count;
        if (budget.Exhausted)
        {
            return (start, 0);
        }

        bool front = _frontFlats && IsFlat(item.Kind);
        float jitter = search ? 0f : Jitter(item);
        bool square = MathF.Abs(item.Width - item.Depth) <= Margin;
        CollectFloorObstacles(0f, item.Height, item.Kind == CounterItemKind.UprightBox);
        Span<float> yaws = stackalloc float[4];
        int yawCount = FillFloorYaws(yaws, jitter, square);
        if (_surface.UseSoftAnchors)
        {
            CollectScoredFloorCandidates(item, yaws, yawCount, front, ref budget);
            return (start, _searchBuffer.Count - start);
        }

        for (int i = 0; i < yawCount && !budget.Exhausted; i++)
        {
            CounterPlacement template = At(item, 0f, 0f, 0f, yaws[i]);
            CollectFloorPositions(template, item.Kind, front, ref budget);
        }

        return (start, _searchBuffer.Count - start);
    }

    internal CounterPlacement SearchCandidateAt(int index) => _searchBuffer[index];

    internal void ReleaseSearchCandidates(int start)
    {
        if (start < _searchBuffer.Count)
        {
            _searchBuffer.RemoveRange(start, _searchBuffer.Count - start);
        }
    }

    private void CollectScoredFloorCandidates(
        CounterItemSpec item,
        Span<float> yaws,
        int yawCount,
        bool front,
        ref CounterSearchBudget budget
    )
    {
        _scoredScratch.Clear();
        int localLimit = MaxSoftNodeProbes;
        for (int i = 0; i < yawCount && !budget.Exhausted && localLimit > 0; i++)
        {
            if (
                i > 0
                && item.Kind == CounterItemKind.UprightBox
                && _scoredScratch.Count >= MaxBacktrackCandidatesPerItem
            )
            {
                break;
            }

            CounterPlacement template = At(item, 0f, 0f, 0f, yaws[i]);
            float yawPenalty =
                item.Kind == CounterItemKind.UprightBox && MathF.Abs(yaws[i]) > 15f ? 2.0f : 0f;
            FillAxisCandidates(template, item.Kind, front);
            for (int yi = 0; yi < _ys.Count && !budget.Exhausted && localLimit > 0; yi++)
            {
                float y = _ys[yi];
                for (int xi = 0; xi < _xs.Count && localLimit > 0; xi++)
                {
                    if (!budget.TryConsume())
                    {
                        break;
                    }

                    localLimit--;
                    CounterPlacement candidate = template.AtCenter(_xs[xi], y);
                    if (CanPlaceFloor(candidate, item.Kind))
                    {
                        float score = ScoreFloorPlacement(candidate, item.Kind) + yawPenalty;
                        _scoredScratch.Add((candidate, score));
                    }
                }
            }
        }

        _scoredScratch.Sort(static (a, b) => a.Score.CompareTo(b.Score));
        RetainDiverseScoredCandidates();
    }

    private Slot? FindFloor(
        CounterItemSpec item,
        bool onEnd,
        ref CounterSearchBudget budget,
        bool? forceFront = null,
        float? minFootprintY = null,
        bool firstValid = false
    )
    {
        if (budget.Exhausted)
        {
            return null;
        }

        bool front = forceFront ?? (_frontFlats && IsFlat(item.Kind));
        float jitter = Jitter(item);
        float width = onEnd ? item.Height : item.Width;
        float height = onEnd ? item.Width : item.Height;
        bool square = MathF.Abs(width - item.Depth) <= Margin;
        CollectFloorObstacles(0f, height, item.Kind == CounterItemKind.UprightBox);
        Span<float> yaws = stackalloc float[4];
        int yawCount = FillFloorYaws(yaws, jitter, square);
        for (int i = 0; i < yawCount && !budget.Exhausted; i++)
        {
            CounterPlacement template = At(item, 0f, 0f, 0f, yaws[i], onEnd);
            if (
                TryFindFloorPosition(
                    template,
                    item.Kind,
                    front,
                    minFootprintY,
                    ref budget,
                    firstValid,
                    out CounterPlacement found
                )
            )
            {
                return new Slot(item.Kind, found, null);
            }
        }

        return null;
    }

    private void CollectFloorObstacles(float minUp, float maxUp, bool itemUpright)
    {
        _obstacles.Clear();
        _propObstacles.Clear();
        _itemObstacles.Clear();
        for (int i = 0; i < _slots.Count; i++)
        {
            CounterPlacement placement = _slots[i].Placement;
            if (
                itemUpright
                || placement.BaseUp == 0f
                || placement.Upright
                || (placement.TopUp > minUp && maxUp > placement.BaseUp)
            )
            {
                _itemObstacles.Add(placement.Footprint);
                _obstacles.Add(placement.Footprint);
            }
        }

        if (_externalObstacles is not null)
        {
            for (int i = 0; i < _externalObstacles.Count; i++)
            {
                CounterPlacement external = _externalObstacles[i];
                if (
                    itemUpright
                    || external.BaseUp == 0f
                    || external.Upright
                    || (external.TopUp > minUp && maxUp > external.BaseUp)
                )
                {
                    _itemObstacles.Add(external.Footprint);
                    _obstacles.Add(external.Footprint);
                }
            }
        }

        CounterPropObstacle[] surfaceProps = _surface.CollisionObstacles;
        for (int i = 0; i < surfaceProps.Length; i++)
        {
            CounterPropObstacle prop = surfaceProps[i];
            if (!prop.OverlapsVertical(minUp, maxUp, _surface.VerticalClearance))
            {
                continue;
            }

            CounterZoneBounds foot = prop.Footprint2D;
            if (!ContainsNearDuplicate(_propObstacles, foot))
            {
                _propObstacles.Add(foot);
                _obstacles.Add(foot);
            }
        }
    }

    private static bool ContainsNearDuplicate(List<CounterZoneBounds> list, CounterZoneBounds rect)
    {
        for (int i = 0; i < list.Count; i++)
        {
            CounterZoneBounds existing = list[i];
            if (
                MathF.Abs(existing.MinX - rect.MinX) <= 0.0005f
                && MathF.Abs(existing.MaxX - rect.MaxX) <= 0.0005f
                && MathF.Abs(existing.MinY - rect.MinY) <= 0.0005f
                && MathF.Abs(existing.MaxY - rect.MaxY) <= 0.0005f
            )
            {
                return true;
            }
        }

        return false;
    }

    private void CollectFloorPositions(
        CounterPlacement template,
        CounterItemKind kind,
        bool front,
        ref CounterSearchBudget budget
    )
    {
        FillAxisCandidates(template, kind, front);
        for (int yi = 0; yi < _ys.Count && !budget.Exhausted; yi++)
        {
            float y = _ys[yi];
            for (int xi = 0; xi < _xs.Count; xi++)
            {
                if (!budget.TryConsume())
                {
                    return;
                }

                CounterPlacement candidate = template.AtCenter(_xs[xi], y);
                if (CanPlaceFloor(candidate, kind))
                {
                    _searchBuffer.Add(candidate);
                }
            }
        }
    }

    private bool TryFindFloorPosition(
        CounterPlacement template,
        CounterItemKind kind,
        bool front,
        float? minFootprintY,
        ref CounterSearchBudget budget,
        bool firstValid,
        out CounterPlacement found
    )
    {
        FillAxisCandidates(template, kind, front);
        float halfD = template.FootprintD / 2f;
        return _surface.UseSoftAnchors
            ? TryFindSoftFloorPosition(
                template,
                kind,
                minFootprintY,
                halfD,
                ref budget,
                firstValid,
                out found
            )
            : TryFindFirstFloorPosition(
                template,
                kind,
                halfD,
                minFootprintY,
                ref budget,
                out found
            );
    }

    private bool TryFindSoftFloorPosition(
        CounterPlacement template,
        CounterItemKind kind,
        float? minFootprintY,
        float halfD,
        ref CounterSearchBudget budget,
        bool firstValid,
        out CounterPlacement found
    )
    {
        (float anchorX, float anchorY) = ResolvePreferredAnchor(kind);
        bool hasBest = false;
        float bestScore = float.PositiveInfinity;
        CounterPlacement best = default;
        int localLimit = MaxSoftNodeProbes;
        for (int yi = 0; yi < _ys.Count && !budget.Exhausted && localLimit > 0; yi++)
        {
            float y = _ys[yi];
            float dySq = (y - anchorY) * (y - anchorY);
            if (hasBest && dySq > bestScore + 0.015f)
            {
                break;
            }

            if (minFootprintY is { } minY && y - halfD < minY)
            {
                continue;
            }

            for (int xi = 0; xi < _xs.Count && localLimit > 0; xi++)
            {
                float x = _xs[xi];
                float dx = x - anchorX;
                if ((hasBest && dx * dx + dySq > bestScore + 0.015f) || !budget.TryConsume())
                {
                    break;
                }

                localLimit--;
                CounterPlacement candidate = template.AtCenter(x, y);
                if (!CanPlaceFloor(candidate, kind))
                {
                    continue;
                }

                if (firstValid)
                {
                    found = candidate;
                    return true;
                }

                float score = ScoreFloorPlacement(candidate, kind);
                if (!hasBest || score < bestScore)
                {
                    hasBest = true;
                    bestScore = score;
                    best = candidate;
                }
            }
        }

        found = best;
        return hasBest;
    }

    private bool TryFindFirstFloorPosition(
        CounterPlacement template,
        CounterItemKind kind,
        float halfD,
        float? minFootprintY,
        ref CounterSearchBudget budget,
        out CounterPlacement found
    )
    {
        for (int yi = 0; yi < _ys.Count && !budget.Exhausted; yi++)
        {
            float y = _ys[yi];
            if (minFootprintY is { } minY && y - halfD < minY)
            {
                continue;
            }

            for (int xi = 0; xi < _xs.Count; xi++)
            {
                if (!budget.TryConsume())
                {
                    found = default;
                    return false;
                }

                CounterPlacement candidate = template.AtCenter(_xs[xi], y);
                if (CanPlaceFloor(candidate, kind))
                {
                    found = candidate;
                    return true;
                }
            }
        }

        found = default;
        return false;
    }

    private void FillAxisCandidates(CounterPlacement template, CounterItemKind kind, bool front)
    {
        CounterZoneBounds zone = _surface.SupportBounds;
        float halfW = template.FootprintW / 2f;
        float halfD = template.FootprintD / 2f;
        (float anchorX, float anchorY) = ResolvePreferredAnchor(kind);
        CollectAxisCoordinates(
            _xs,
            zone.MinX,
            zone.MaxX,
            halfW,
            isX: true,
            descending: false,
            anchor: _surface.UseSoftAnchors ? anchorX : null
        );
        CollectAxisCoordinates(
            _ys,
            zone.MinY,
            zone.MaxY,
            halfD,
            isX: false,
            descending: front,
            anchor: _surface.UseSoftAnchors ? anchorY : null
        );
    }

    private void CollectAxisCoordinates(
        List<float> target,
        float minEdge,
        float maxEdge,
        float halfSpan,
        bool isX,
        bool descending,
        float? anchor
    )
    {
        target.Clear();
        float minCoord = minEdge + Margin + halfSpan;
        float maxCoord = maxEdge - Margin - halfSpan;
        AddBoundedCoordinate(target, minCoord, minEdge, maxEdge, halfSpan);
        AddBoundedCoordinate(target, maxCoord, minEdge, maxEdge, halfSpan);
        if (anchor is { } preferred)
        {
            AddBoundedCoordinate(target, preferred, minEdge, maxEdge, halfSpan);
        }

        float offset = MathF.Max(Gap, _surface.LateralClearance) + Margin + halfSpan;
        for (int i = 0; i < _obstacles.Count; i++)
        {
            CounterZoneBounds rect = _obstacles[i];
            float high = (isX ? rect.MaxX : rect.MaxY) + offset;
            float low = (isX ? rect.MinX : rect.MinY) - offset;
            AddBoundedCoordinate(target, high, minEdge, maxEdge, halfSpan);
            AddBoundedCoordinate(target, low, minEdge, maxEdge, halfSpan);
        }

        SortAndDeduplicate(target, descending, anchor, _surface.UseSoftAnchors);
    }

    private static void AddBoundedCoordinate(
        List<float> target,
        float value,
        float minEdge,
        float maxEdge,
        float halfSpan
    )
    {
        if (value - halfSpan >= minEdge && value + halfSpan <= maxEdge)
        {
            target.Add(value);
        }
    }

    private static void SortAndDeduplicate(
        List<float> values,
        bool descending,
        float? anchor,
        bool useSoftAnchors
    )
    {
        if (values.Count <= 1)
        {
            return;
        }

        float tolerance = useSoftAnchors ? 0.001f : 1e-5f;
        values.Sort();
        CompactSorted(values, tolerance);
        if (useSoftAnchors && anchor is { } preferred)
        {
            values.Sort((a, b) => MathF.Abs(a - preferred).CompareTo(MathF.Abs(b - preferred)));
        }
        else if (descending)
        {
            values.Reverse();
        }
    }

    private static void CompactSorted(List<float> values, float tolerance)
    {
        if (values.Count <= 2)
        {
            return;
        }

        float last = values[^1];
        int write = 1;
        for (int i = 1; i < values.Count - 1; i++)
        {
            if (MathF.Abs(values[i] - values[write - 1]) > tolerance)
            {
                values[write++] = values[i];
            }
        }

        if (MathF.Abs(last - values[write - 1]) > 1e-5f)
        {
            values[write++] = last;
        }

        if (write < values.Count)
        {
            values.RemoveRange(write, values.Count - write);
        }
    }

    private static float Jitter(CounterItemSpec item)
    {
        float limit = item.Kind == CounterItemKind.UprightBox ? 1.5f : 2.5f;
        uint hash = unchecked((uint)item.LineIndex * 2654435761u + 1013904223u);
        return (hash % 101 / 50f - 1f) * limit;
    }

    private static int FillFloorYaws(Span<float> target, float jitter, bool square)
    {
        int count = 0;
        if (jitter != 0f)
        {
            target[count++] = jitter;
        }

        target[count++] = 0f;
        if (!square)
        {
            if (jitter != 0f)
            {
                target[count++] = 90f + jitter;
            }

            target[count++] = 90f;
        }

        return count;
    }

    private static CounterPlacement At(
        CounterItemSpec item,
        float x,
        float y,
        float up,
        float yaw,
        bool onEnd = false
    ) => CounterPlacement.FromPose(item, x, y, up, yaw, onEnd);
}
