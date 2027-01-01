using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterPropObstacle(
    string Name,
    float MinX,
    float MaxX,
    float MinY,
    float MaxY,
    float MinUp,
    float MaxUp
)
{
    public string Name { get; } = Name;

    public float MinX { get; } = MinX;

    public float MaxX { get; } = MaxX;

    public float MinY { get; } = MinY;

    public float MaxY { get; } = MaxY;

    public float MinUp { get; } = MinUp;

    public float MaxUp { get; } = MaxUp;

    public CounterZoneBounds Footprint2D => new(MinX, MaxX, MinY, MaxY);

    public CounterBox3D AsBox3D() => new(MinX, MaxX, MinY, MaxY, MinUp, MaxUp);

    public bool OverlapsVertical(float minUp, float maxUp, float verticalClearance) =>
        maxUp + verticalClearance > MinUp && MaxUp + verticalClearance > minUp;

    public bool Intersects(CounterBox3D box, float lateralClearance, float verticalClearance) =>
        box.MaxX + lateralClearance > MinX
        && MaxX + lateralClearance > box.MinX
        && box.MaxY + lateralClearance > MinY
        && MaxY + lateralClearance > box.MinY
        && OverlapsVertical(box.MinUp, box.MaxUp, verticalClearance);
}

public sealed class CounterSurface
{
    public const float DefaultEdgeInsetMeters = 0.012f;
    public const float DefaultLateralClearanceMeters = 0.008f;
    public const float DefaultVerticalClearanceMeters = 0.001f;
    public const float DefaultGoodsAnchorX = 0.365f;
    public const float DefaultGoodsAnchorY = 0.060f;
    public const float DefaultBaggingAnchorX = 0.530f;
    public const float DefaultBaggingAnchorY = 0.085f;

    private readonly CounterPropObstacle[] _obstacles;
    private readonly CounterPropObstacle[] _collisionObstacles;
    private readonly CounterPropObstacle[] _posOccluders;

    public CounterSurface(
        CounterZoneBounds supportBounds,
        IReadOnlyList<CounterPropObstacle> obstacles,
        float lateralClearance = DefaultLateralClearanceMeters,
        float verticalClearance = DefaultVerticalClearanceMeters,
        (float X, float Y)? goodsAnchor = null,
        (float X, float Y)? baggingAnchor = null,
        bool useSoftAnchors = true
    )
    {
        SupportBounds = supportBounds;
        _obstacles = CopyObstacles(obstacles);
        _collisionObstacles = DeduplicateCollisionObstacles(_obstacles);
        _posOccluders = Array.FindAll(
            _obstacles,
            static obstacle =>
                obstacle.MaxUp > 0.04f
                && obstacle.Name?.Contains("POS", StringComparison.OrdinalIgnoreCase) == true
        );
        LateralClearance = MathF.Max(0f, lateralClearance);
        VerticalClearance = MathF.Max(0f, verticalClearance);
        GoodsAnchor = goodsAnchor ?? (DefaultGoodsAnchorX, DefaultGoodsAnchorY);
        BaggingAnchor = baggingAnchor ?? (DefaultBaggingAnchorX, DefaultBaggingAnchorY);
        UseSoftAnchors = useSoftAnchors;
    }

    public CounterZoneBounds SupportBounds { get; }

    public IReadOnlyList<CounterPropObstacle> Obstacles => _obstacles;

    public float LateralClearance { get; }

    public float VerticalClearance { get; }

    public (float X, float Y) GoodsAnchor { get; }

    public (float X, float Y) BaggingAnchor { get; }

    public bool UseSoftAnchors { get; }

    public static CounterSurface FromZone(CounterZoneBounds zone, CounterZoneBounds? keepOut = null)
    {
        CounterPropObstacle[] obstacles = keepOut is { } blocked
            ?
            [
                new CounterPropObstacle(
                    "KeepOut",
                    blocked.MinX,
                    blocked.MaxX,
                    blocked.MinY,
                    blocked.MaxY,
                    -0.01f,
                    2.0f
                ),
            ]
            : [];
        return new CounterSurface(
            zone,
            obstacles,
            lateralClearance: CounterZoneBounds.GapMeters,
            verticalClearance: DefaultVerticalClearanceMeters,
            goodsAnchor: ((zone.MinX + zone.MaxX) * 0.5f, (zone.MinY + zone.MaxY) * 0.5f),
            baggingAnchor: ((zone.MinX + zone.MaxX) * 0.5f, (zone.MinY + zone.MaxY) * 0.5f),
            useSoftAnchors: false
        );
    }

    public bool IsFootprintSupported(CounterZoneBounds footprint) =>
        SupportBounds.Contains(footprint);

    public bool IntersectsAnyObstacle(CounterBox3D box, float? lateralOverride = null)
    {
        float lateral = lateralOverride ?? LateralClearance;
        for (int i = 0; i < _collisionObstacles.Length; i++)
        {
            if (_collisionObstacles[i].Intersects(box, lateral, VerticalClearance))
            {
                return true;
            }
        }

        return false;
    }

    public bool IsBoxSupportedAndClear(CounterBox3D box, float? lateralOverride = null) =>
        SupportBounds.Contains(new CounterZoneBounds(box.MinX, box.MaxX, box.MinY, box.MaxY))
        && !IntersectsAnyObstacle(box, lateralOverride);

    public bool IsPlacementValid(CounterPlacement placement) =>
        placement.BaseUp >= -0.0001f
        && IsBoxSupportedAndClear(CounterFlightPlanner.RestingBox(placement));

    public bool IsVisibleFromClerk(CounterPlacement placement)
    {
        for (int i = 0; i < _posOccluders.Length; i++)
        {
            CounterPropObstacle obstacle = _posOccluders[i];
            if (BlocksClerkView(placement, obstacle.Footprint2D, obstacle.MaxUp))
            {
                return false;
            }
        }

        return true;
    }

    internal static bool BlocksClerkView(
        CounterPlacement placement,
        CounterZoneBounds blocker,
        float blockerTop
    )
    {
        // A flat needs a visible strip of its top for pointer rays. Check the edge
        // closest to the clerk against the blocker and its projected shadow.
        const float ClickableStrip = 0.025f;
        CounterZoneBounds footprint = placement.Footprint;
        float rise = blockerTop - placement.TopUp;
        float nearEdge = footprint.MaxY - ClickableStrip;
        return rise > 0.04f
            && footprint.MinX + ClickableStrip > blocker.MinX
            && footprint.MaxX - ClickableStrip < blocker.MaxX
            && nearEdge < blocker.MaxY
            && nearEdge + rise * 0.7f > blocker.MinY;
    }

    internal CounterPropObstacle[] CollisionObstacles => _collisionObstacles;

    internal void CollectObstaclesInHeightBand(
        float minUp,
        float maxUp,
        List<CounterZoneBounds> target
    )
    {
        for (int i = 0; i < _collisionObstacles.Length; i++)
        {
            CounterPropObstacle obstacle = _collisionObstacles[i];
            if (obstacle.OverlapsVertical(minUp, maxUp, VerticalClearance))
            {
                target.Add(obstacle.Footprint2D);
            }
        }
    }

    internal float MaxObstacleTopInFootprint(CounterZoneBounds footprint, float lateralMargin)
    {
        float maxTop = 0f;
        for (int i = 0; i < _collisionObstacles.Length; i++)
        {
            CounterPropObstacle obstacle = _collisionObstacles[i];
            if (
                obstacle.Footprint2D.Intersects(footprint, lateralMargin)
                && obstacle.MaxUp > maxTop
            )
            {
                maxTop = obstacle.MaxUp;
            }
        }

        return maxTop;
    }

    private static CounterPropObstacle[] DeduplicateCollisionObstacles(CounterPropObstacle[] source)
    {
        if (source.Length <= 1)
        {
            return source;
        }

        var kept = new List<CounterPropObstacle>(source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            CounterPropObstacle candidate = source[i];
            bool subsumed = false;
            for (int j = 0; j < source.Length; j++)
            {
                if (j == i)
                {
                    continue;
                }

                CounterPropObstacle other = source[j];
                if (ContainsBox(other, candidate) && (j < i || !ContainsBox(candidate, other)))
                {
                    subsumed = true;
                    break;
                }
            }

            if (!subsumed)
            {
                kept.Add(candidate);
            }
        }

        // Check larger props first so invalid placements reject in fewer iterations.
        kept.Sort(
            static (a, b) =>
                ((b.MaxX - b.MinX) * (b.MaxY - b.MinY)).CompareTo(
                    (a.MaxX - a.MinX) * (a.MaxY - a.MinY)
                )
        );
        return kept.ToArray();
    }

    private static bool ContainsBox(CounterPropObstacle outer, CounterPropObstacle inner) =>
        outer.MinX <= inner.MinX + 0.0005f
        && outer.MaxX >= inner.MaxX - 0.0005f
        && outer.MinY <= inner.MinY + 0.0005f
        && outer.MaxY >= inner.MaxY - 0.0005f
        && outer.MinUp <= inner.MinUp + 0.0005f
        && outer.MaxUp >= inner.MaxUp - 0.0005f;

    private static CounterPropObstacle[] CopyObstacles(IReadOnlyList<CounterPropObstacle> obstacles)
    {
        if (obstacles.Count == 0)
        {
            return [];
        }

        var copy = new CounterPropObstacle[obstacles.Count];
        for (int i = 0; i < copy.Length; i++)
        {
            copy[i] = obstacles[i];
        }

        return copy;
    }
}
