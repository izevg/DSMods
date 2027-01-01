using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public sealed class BaggingPackerSnapshot
{
    internal BaggingPackerSnapshot(CounterPackingSurface.Slot[] slots) => Slots = slots;

    internal CounterPackingSurface.Slot[] Slots { get; }
}

public sealed class BaggingZonePacker
{
    public const float StackGapMeters = 0.001f;

    // Leave room for a later wide base away from the front-right bag stand.
    private readonly CounterPackingSurface _surface;

    public BaggingZonePacker(CounterZoneBounds zone, CounterZoneBounds? keepOut = null)
        : this(CounterSurface.FromZone(zone, keepOut)) { }

    public BaggingZonePacker(CounterSurface surface) =>
        _surface = new CounterPackingSurface(
            surface,
            frontFlats: false,
            stackGap: StackGapMeters,
            preferGoodsSide: false
        );

    public CounterSurface Surface => _surface.Surface;

    public BaggingPackerSnapshot CaptureSnapshot() => new(_surface.CaptureSlotsSnapshot());

    public void RestoreSnapshot(BaggingPackerSnapshot snapshot) =>
        _surface.RestoreSlotsSnapshot(snapshot.Slots);

    public bool TryPlaceWithoutInsertion(
        CounterItemSpec item,
        out CounterPlacement placement,
        int pendingLargeFlatCount = 0,
        IReadOnlyList<CounterPlacement>? externalObstacles = null
    ) =>
        TryPlaceWithoutInsertion(
            item,
            out placement,
            pendingLargeFlatCount,
            externalObstacles,
            shared: null
        );

    public bool TryPlaceWithoutInsertion(
        CounterItemSpec item,
        out CounterPlacement placement,
        int pendingLargeFlatCount,
        IReadOnlyList<CounterPlacement>? externalObstacles,
        CounterScanBudget? shared
    )
    {
        bool hasExternal = externalObstacles is not null && externalObstacles.Count > 0;
        _surface.SetExternalObstacles(externalObstacles);
        try
        {
            if (pendingLargeFlatCount > 0 && TryReserved(item, out placement, shared))
            {
                return true;
            }

            if (TryPlaceNonInsertion(item, out placement, shared))
            {
                return true;
            }

            if (hasExternal)
            {
                _surface.SetExternalObstacles(null);
                return (pendingLargeFlatCount > 0 && TryReserved(item, out placement, shared))
                    || TryPlaceNonInsertion(item, out placement, shared);
            }

            return false;
        }
        finally
        {
            _surface.SetExternalObstacles(null);
        }
    }

    /// <summary>Reserves a slot, reporting any earlier scans lifted by an insertion below them.</summary>
    public bool TryPlace(
        CounterItemSpec item,
        out CounterPlacement placement,
        out IReadOnlyList<CounterPlacement> lifted,
        int pendingLargeFlatCount = 0,
        IReadOnlyList<CounterPlacement>? externalObstacles = null
    ) =>
        TryPlace(
            item,
            out placement,
            out lifted,
            pendingLargeFlatCount,
            externalObstacles,
            shared: null
        );

    public bool TryPlace(
        CounterItemSpec item,
        out CounterPlacement placement,
        out IReadOnlyList<CounterPlacement> lifted,
        int pendingLargeFlatCount,
        IReadOnlyList<CounterPlacement>? externalObstacles,
        CounterScanBudget? shared
    )
    {
        bool hasExternal = externalObstacles is not null && externalObstacles.Count > 0;
        _surface.SetExternalObstacles(externalObstacles);
        try
        {
            lifted = [];
            if (pendingLargeFlatCount > 0 && TryReserved(item, out placement, shared))
            {
                return true;
            }

            if (_surface.TryInsertUnder(item, out placement, out lifted, shared))
            {
                return true;
            }

            if (hasExternal)
            {
                _surface.SetExternalObstacles(null);
                if (_surface.TryInsertUnder(item, out placement, out lifted, shared))
                {
                    return true;
                }

                _surface.SetExternalObstacles(externalObstacles);
            }

            if (TryPlaceNonInsertion(item, out placement, shared))
            {
                return true;
            }

            if (hasExternal)
            {
                _surface.SetExternalObstacles(null);
                return (pendingLargeFlatCount > 0 && TryReserved(item, out placement, shared))
                    || TryPlaceNonInsertion(item, out placement, shared);
            }

            return false;
        }
        finally
        {
            _surface.SetExternalObstacles(null);
        }
    }

    private bool TryReserved(
        CounterItemSpec item,
        out CounterPlacement placement,
        CounterScanBudget? shared
    )
    {
        var budget = new CounterSearchBudget(CounterPackingSurface.DefaultDirectBudget, shared);
        return _surface.TryStandOnEndReserved(item, out placement, ref budget);
    }

    private bool TryPlaceNonInsertion(
        CounterItemSpec item,
        out CounterPlacement placement,
        CounterScanBudget? shared
    )
    {
        var budget = new CounterSearchBudget(CounterPackingSurface.DefaultDirectBudget, shared);
        if (
            (item.Kind is CounterItemKind.FlatStackable or CounterItemKind.RolledScroll)
            && item.HasPhysicalDimensions
            && _surface.TryStack(item, out placement, ref budget, preferTidy: true)
        )
        {
            return true;
        }

        budget = new CounterSearchBudget(CounterPackingSurface.DefaultDirectBudget, shared);
        if (_surface.TryPlace(item, out placement, ref budget))
        {
            return true;
        }

        budget = new CounterSearchBudget(CounterPackingSurface.DefaultDirectBudget, shared);
        return _surface.TryStandOnEnd(item, out placement, ref budget);
    }
}
