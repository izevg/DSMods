using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

[StructLayout(LayoutKind.Auto)]
internal struct CounterSearchBudget(int limit, CounterScanBudget? shared = null)
{
    internal int Remaining { get; private set; } = limit;

    internal int Evaluations { get; private set; }

    internal bool Exhausted => Remaining <= 0 || shared?.Exhausted == true;

    internal bool TryConsume()
    {
        if (Remaining <= 0 || (shared is not null && !shared.TryEvaluate()))
        {
            return false;
        }

        Remaining--;
        Evaluations++;
        return true;
    }

    internal void AddReserve(int extra)
    {
        if (extra > 0)
        {
            Remaining += extra;
        }
    }
}

internal sealed partial class CounterPackingSurface
{
    private const float TidyHeight = 0.12f;

    private const float MatchingSizeTolerance = 0.01f;

    private const float Margin = 0.0001f;

    private const float Gap = CounterZoneBounds.GapMeters;

    private const int MaxBacktrackCandidatesPerItem = 12;

    private const int MaxSoftNodeProbes = 1280;

    internal const int DefaultDirectBudget = 2048;

    private readonly CounterSurface _surface;

    private readonly bool _frontFlats;

    private readonly float _stackGap;

    private readonly bool _preferGoodsSide;

    private IReadOnlyList<CounterPlacement>? _externalObstacles;

    private readonly bool _keepFlatsVisible;

    private readonly List<Slot> _slots = [];

    private readonly List<CounterZoneBounds> _obstacles = [];

    private readonly List<CounterZoneBounds> _propObstacles = [];

    private readonly List<CounterZoneBounds> _itemObstacles = [];

    private readonly List<float> _xs = [];

    private readonly List<float> _ys = [];

    private readonly List<CounterPlacement> _supports = [];

    private readonly List<float> _transverse = [];

    private readonly List<CounterPlacement> _searchBuffer = [];

    private readonly List<(CounterPlacement Placement, float Score)> _scoredScratch = [];

    internal CounterPackingSurface(
        CounterZoneBounds zone,
        CounterZoneBounds? keepOut = null,
        bool frontFlats = true,
        float stackGap = 0f
    )
        : this(
            CounterSurface.FromZone(zone, keepOut),
            frontFlats,
            stackGap,
            preferGoodsSide: true,
            externalObstacles: null
        ) { }

    internal CounterPackingSurface(
        CounterSurface surface,
        bool frontFlats = true,
        float stackGap = 0f,
        bool preferGoodsSide = true,
        IReadOnlyList<CounterPlacement>? externalObstacles = null,
        bool keepFlatsVisible = false
    )
    {
        _surface = surface;
        _frontFlats = frontFlats;
        _stackGap = stackGap;
        _preferGoodsSide = preferGoodsSide;
        _externalObstacles = externalObstacles;
        _keepFlatsVisible = keepFlatsVisible && surface.UseSoftAnchors;
    }

    [StructLayout(LayoutKind.Auto)]
    internal readonly record struct Slot(
        CounterItemKind Kind,
        CounterPlacement Placement,
        int? SupportLine
    )
    {
        internal CounterItemKind Kind { get; } = Kind;
        internal CounterPlacement Placement { get; } = Placement;
        internal int? SupportLine { get; } = SupportLine;
    }

    internal Slot[] CaptureSlotsSnapshot() => _slots.ToArray();

    internal void RestoreSlotsSnapshot(Slot[] snapshot)
    {
        _slots.Clear();
        _slots.AddRange(snapshot);
    }

    internal int Count => _slots.Count;

    internal CounterSurface Surface => _surface;

    internal void SetExternalObstacles(IReadOnlyList<CounterPlacement>? obstacles) =>
        _externalObstacles = obstacles;

    internal CounterPlacement PlacementAt(int index) => _slots[index].Placement;

    internal CounterPlacement[] GetPlacements()
    {
        var result = new CounterPlacement[_slots.Count];
        for (int i = 0; i < _slots.Count; i++)
        {
            result[i] = _slots[i].Placement;
        }

        return result;
    }

    internal void ClearSlots() => _slots.Clear();

    internal void Push(CounterItemSpec item, CounterPlacement placement) =>
        _slots.Add(new Slot(item.Kind, placement, null));

    internal void Pop() => _slots.RemoveAt(_slots.Count - 1);

    internal bool TryPlace(CounterItemSpec item, out CounterPlacement placement)
    {
        var budget = new CounterSearchBudget(DefaultDirectBudget);
        return TryPlace(item, out placement, ref budget);
    }

    internal bool TryPlace(
        CounterItemSpec item,
        out CounterPlacement placement,
        ref CounterSearchBudget budget
    )
    {
        placement = default;
        if (!item.HasPhysicalDimensions || budget.Exhausted)
        {
            return false;
        }

        Slot? available =
            (IsFlat(item.Kind) ? FindStack(item, tidy: true, ref budget) : null)
            ?? FindFloor(item, onEnd: false, ref budget)
            ?? FindStack(item, tidy: false, ref budget);
        return Reserve(available, out placement);
    }

    internal bool HasRevealPosition(CounterItemSpec item, ref CounterSearchBudget budget) =>
        item.HasPhysicalDimensions
        && FindFloor(item, onEnd: false, ref budget, firstValid: true).HasValue;

    internal bool TryStack(
        CounterItemSpec item,
        out CounterPlacement placement,
        bool preferTidy = false
    )
    {
        var budget = new CounterSearchBudget(DefaultDirectBudget);
        return TryStack(item, out placement, ref budget, preferTidy);
    }

    internal bool TryStack(
        CounterItemSpec item,
        out CounterPlacement placement,
        ref CounterSearchBudget budget,
        bool preferTidy = false
    ) =>
        Reserve(
            (preferTidy && IsFlat(item.Kind) ? FindStack(item, tidy: true, ref budget) : null)
                ?? FindStack(item, tidy: false, ref budget),
            out placement
        );

    internal bool TryStandOnEnd(
        CounterItemSpec item,
        out CounterPlacement placement,
        ref CounterSearchBudget budget
    )
    {
        placement = default;
        if (
            item.Kind != CounterItemKind.UprightBox
            || !item.CanStandOnEnd
            || !item.HasPhysicalDimensions
        )
        {
            return false;
        }

        return Reserve(FindFloor(item, onEnd: true, ref budget), out placement);
    }

    internal bool TryStandOnEndReserved(
        CounterItemSpec item,
        out CounterPlacement placement,
        ref CounterSearchBudget budget
    )
    {
        placement = default;
        if (
            item.Kind != CounterItemKind.UprightBox
            || !item.CanStandOnEnd
            || !item.HasPhysicalDimensions
        )
        {
            return false;
        }

        float? minReservedY = null;
        if (!_surface.UseSoftAnchors)
        {
            CounterZoneBounds zone = _surface.SupportBounds;
            minReservedY =
                _surface.Obstacles.Count > 0
                    ? _surface.Obstacles[0].MinY - Gap
                    : (zone.MinY + zone.MaxY) * 0.5f;
        }

        return Reserve(
            FindFloor(item, onEnd: true, ref budget, forceFront: true, minFootprintY: minReservedY),
            out placement
        );
    }

    private bool Reserve(Slot? available, out CounterPlacement placement)
    {
        if (available is not { } slot)
        {
            placement = default;
            return false;
        }

        placement = slot.Placement;
        _slots.Add(slot);
        return true;
    }
}
