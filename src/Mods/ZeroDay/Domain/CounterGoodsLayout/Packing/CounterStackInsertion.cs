using System;
using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

internal sealed partial class CounterPackingSurface
{
    private const int MaxInsertionChecks = 512;

    private readonly List<Slot> _insertCandidates = [];
    private readonly List<int> _liftOrder = [];
    private readonly List<(int Index, Slot Updated)> _liftMoves = [];
    private readonly Dictionary<int, CounterPlacement> _liftPositions = [];
    private readonly HashSet<int> _movedIndices = [];
    private readonly List<CounterPlacement> _unaffected = [];
    private readonly List<CounterPlacement> _occupiedScratch = [];

    internal bool TryInsertUnder(
        CounterItemSpec item,
        out CounterPlacement placement,
        out IReadOnlyList<CounterPlacement> lifted,
        CounterScanBudget? shared = null
    )
    {
        placement = default;
        lifted = [];
        if (!IsFlat(item.Kind) || !item.HasPhysicalDimensions || shared?.Exhausted == true)
        {
            return false;
        }

        CollectInsertionCandidates(item);
        var budget = new CounterSearchBudget(MaxInsertionChecks, shared);
        for (int i = 0; i < _insertCandidates.Count && budget.TryConsume(); i++)
        {
            Slot candidate = _insertCandidates[i];
            if (TryLiftOver(candidate, out lifted))
            {
                placement = candidate.Placement;
                return true;
            }
        }

        return false;
    }

    private void CollectInsertionCandidates(CounterItemSpec item)
    {
        _insertCandidates.Clear();
        Span<float> yaws = [0f, 90f];
        for (int s = 0; s < _slots.Count; s++)
        {
            Slot slot = _slots[s];
            CounterPlacement anchor = slot.Placement;
            if (!CanInsertBelow(item, slot.Kind, anchor))
            {
                continue;
            }

            for (int yi = 0; yi < yaws.Length; yi++)
            {
                AddInsertionCandidatesForYaw(item, slot, anchor, yaws[yi]);
            }
        }
    }

    private void AddInsertionCandidatesForYaw(
        CounterItemSpec item,
        Slot slot,
        CounterPlacement anchor,
        float yaw
    )
    {
        CounterPlacement centered = At(item, anchor.CenterX, anchor.CenterY, anchor.BaseUp, yaw);
        _insertCandidates.Add(new Slot(item.Kind, CenterOverSupport(centered), slot.SupportLine));
        float x = (centered.FootprintW - anchor.FootprintW) / 2f;
        float y = (centered.FootprintD - anchor.FootprintD) / 2f;
        AddAlignedCandidate(
            item.Kind,
            centered,
            anchor.CenterX - x,
            anchor.CenterY - y,
            slot.SupportLine
        );
        AddAlignedCandidate(
            item.Kind,
            centered,
            anchor.CenterX + x,
            anchor.CenterY - y,
            slot.SupportLine
        );
        AddAlignedCandidate(
            item.Kind,
            centered,
            anchor.CenterX - x,
            anchor.CenterY + y,
            slot.SupportLine
        );
        AddAlignedCandidate(
            item.Kind,
            centered,
            anchor.CenterX + x,
            anchor.CenterY + y,
            slot.SupportLine
        );
        AddObstacleNudgedCandidates(item.Kind, centered, slot.SupportLine);
    }

    private void AddAlignedCandidate(
        CounterItemKind kind,
        CounterPlacement centered,
        float cx,
        float cy,
        int? supportLine
    ) =>
        _insertCandidates.Add(
            new Slot(kind, CenterOverSupport(centered.AtCenter(cx, cy)), supportLine)
        );

    private void AddObstacleNudgedCandidates(
        CounterItemKind kind,
        CounterPlacement centered,
        int? supportLine
    )
    {
        IReadOnlyList<CounterPropObstacle> obstacles = _surface.Obstacles;
        if (obstacles.Count == 0)
        {
            return;
        }

        CounterBox3D box = CounterFlightPlanner.RestingBox(centered);
        float clearX = _surface.LateralClearance + Margin + centered.FootprintW * 0.5f;
        float clearY = _surface.LateralClearance + Margin + centered.FootprintD * 0.5f;
        for (int i = 0; i < obstacles.Count; i++)
        {
            CounterPropObstacle obs = obstacles[i];
            if (!obs.Intersects(box, _surface.LateralClearance, _surface.VerticalClearance))
            {
                continue;
            }

            AddAlignedCandidate(kind, centered, obs.MinX - clearX, centered.CenterY, supportLine);
            AddAlignedCandidate(kind, centered, obs.MaxX + clearX, centered.CenterY, supportLine);
            AddAlignedCandidate(kind, centered, centered.CenterX, obs.MinY - clearY, supportLine);
            AddAlignedCandidate(kind, centered, centered.CenterX, obs.MaxY + clearY, supportLine);
        }
    }

    private static bool CanInsertBelow(
        CounterItemSpec item,
        CounterItemKind kind,
        CounterPlacement anchor
    ) =>
        kind is CounterItemKind.FlatStackable or CounterItemKind.RolledScroll
        && (
            item.Kind == CounterItemKind.FlatBase
            || kind == CounterItemKind.RolledScroll
            || item.Width * item.Depth > anchor.FootprintW * anchor.FootprintD + Margin
        );

    private bool TryLiftOver(Slot foundation, out IReadOnlyList<CounterPlacement> lifted)
    {
        lifted = [];
        CounterPlacement basePlacement = foundation.Placement;
        if (
            !_surface.IsPlacementValid(basePlacement)
            || CollidesWithExternal(basePlacement)
            || !HasSupport(foundation)
        )
        {
            return false;
        }

        PlanLift(foundation);
        if (_liftMoves.Count == 0 || !CanLift(basePlacement))
        {
            return false;
        }

        var result = new CounterPlacement[_liftMoves.Count];
        for (int i = 0; i < _liftMoves.Count; i++)
        {
            (int index, Slot updated) = _liftMoves[i];
            _slots[index] = updated;
            result[i] = updated.Placement;
        }

        _slots.Add(foundation);
        lifted = result;
        return true;
    }

    private bool HasSupport(Slot foundation)
    {
        if (foundation.SupportLine is not int supportLine)
        {
            return foundation.Placement.BaseUp == 0f;
        }

        for (int i = 0; i < _slots.Count; i++)
        {
            Slot slot = _slots[i];
            if (
                slot.Placement.LineIndex == supportLine
                && CanSupport(slot.Kind, foundation.Kind)
                && MathF.Abs(foundation.Placement.BaseUp - StackBaseUp(slot.Placement)) <= Margin
                && FitsSupport(foundation.Placement, slot.Placement, foundation.Kind, tidy: false)
            )
            {
                return true;
            }
        }

        return false;
    }

    private void PlanLift(Slot foundation)
    {
        _liftOrder.Clear();
        for (int i = 0; i < _slots.Count; i++)
        {
            _liftOrder.Add(i);
        }

        _liftOrder.Sort((a, b) => _slots[a].Placement.BaseUp.CompareTo(_slots[b].Placement.BaseUp));
        _liftPositions.Clear();
        _liftMoves.Clear();
        for (int oi = 0; oi < _liftOrder.Count; oi++)
        {
            int index = _liftOrder[oi];
            Slot slot = _slots[index];
            CounterPlacement support;
            if (IsLiftRoot(slot, foundation))
            {
                support = foundation.Placement;
            }
            else if (
                slot.SupportLine is not int parent
                || !_liftPositions.TryGetValue(parent, out support)
            )
            {
                continue;
            }

            CounterPlacement updated = slot.Placement.AtBase(StackBaseUp(support));
            _liftPositions.Add(updated.LineIndex, updated);
            _liftMoves.Add((index, new Slot(slot.Kind, updated, support.LineIndex)));
        }
    }

    private static bool IsLiftRoot(Slot slot, Slot foundation) =>
        slot.Kind is CounterItemKind.FlatStackable or CounterItemKind.RolledScroll
        && slot.SupportLine == foundation.SupportLine
        && slot.Placement.Footprint.Intersects(foundation.Placement.Footprint, 0f);

    private bool CanLift(CounterPlacement foundation)
    {
        _movedIndices.Clear();
        for (int i = 0; i < _liftMoves.Count; i++)
        {
            _movedIndices.Add(_liftMoves[i].Index);
        }

        _unaffected.Clear();
        for (int i = 0; i < _slots.Count; i++)
        {
            if (!_movedIndices.Contains(i))
            {
                CounterPlacement unaffected = _slots[i].Placement;
                if (Collides(foundation, unaffected))
                {
                    return false;
                }

                _unaffected.Add(unaffected);
            }
        }

        _occupiedScratch.Clear();
        _occupiedScratch.AddRange(_unaffected);
        _occupiedScratch.Add(foundation);
        for (int i = 0; i < _liftMoves.Count; i++)
        {
            (int index, Slot updated) = _liftMoves[i];
            if (
                !_surface.IsPlacementValid(updated.Placement)
                || CollidesWithExternal(updated.Placement)
                || !CanLiftSlot(_slots[index], updated, foundation)
                || CollidesWithAny(updated.Placement, _occupiedScratch)
            )
            {
                return false;
            }

            _occupiedScratch.Add(updated.Placement);
        }

        return true;
    }

    private static bool CollidesWithAny(CounterPlacement candidate, List<CounterPlacement> others)
    {
        for (int i = 0; i < others.Count; i++)
        {
            if (Collides(candidate, others[i]))
            {
                return true;
            }
        }

        return false;
    }

    private bool CanLiftSlot(Slot before, Slot updated, CounterPlacement foundation)
    {
        if (
            updated.SupportLine == foundation.LineIndex
            && !FitsSupport(updated.Placement, foundation, updated.Kind, tidy: false)
        )
        {
            return false;
        }

        for (int i = 0; i < _unaffected.Count; i++)
        {
            CounterPlacement other = _unaffected[i];
            if (other.LineIndex != before.SupportLine && TouchesSupport(before.Placement, other))
            {
                return false;
            }
        }

        return true;
    }

    private bool TouchesSupport(CounterPlacement item, CounterPlacement support) =>
        MathF.Abs(item.BaseUp - support.TopUp) <= _stackGap + Margin
        && item.Footprint.Intersects(support.Footprint, 0f);
}
