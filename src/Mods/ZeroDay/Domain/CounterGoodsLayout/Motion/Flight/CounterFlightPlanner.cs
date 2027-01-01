using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterBox3D(
    float MinX,
    float MaxX,
    float MinY,
    float MaxY,
    float MinUp,
    float MaxUp
)
{
    public float MinX { get; } = MinX;

    public float MaxX { get; } = MaxX;

    public float MinY { get; } = MinY;

    public float MaxY { get; } = MaxY;

    public float MinUp { get; } = MinUp;

    public float MaxUp { get; } = MaxUp;

    public bool Intersects(CounterBox3D other, float epsilon = 0.0001f) =>
        MathF.Min(MaxX, other.MaxX) - MathF.Max(MinX, other.MinX) > epsilon
        && MathF.Min(MaxY, other.MaxY) - MathF.Max(MinY, other.MinY) > epsilon
        && MathF.Min(MaxUp, other.MaxUp) - MathF.Max(MinUp, other.MinUp) > epsilon;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterFlightLeg(
    CounterPlacement From,
    CounterPlacement To,
    float Duration,
    float Delay,
    float Lift
)
{
    public CounterPlacement From { get; } = From;

    public CounterPlacement To { get; } = To;

    public float Duration { get; } = Duration;

    public float Delay { get; } = Delay;

    public float Lift { get; } = Lift;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterFlightPlan(
    CounterFlightLeg FirstLeg,
    CounterFlightLeg? SecondLeg,
    float ReflowDelay,
    bool IsValid = true
)
{
    public CounterFlightLeg FirstLeg { get; } = FirstLeg;

    public CounterFlightLeg? SecondLeg { get; } = SecondLeg;

    public float ReflowDelay { get; } = ReflowDelay;

    public bool IsValid { get; } = IsValid;

    public bool HasWaypoint => SecondLeg.HasValue;

    public float TotalDuration =>
        SecondLeg is { } second
            ? second.Delay + second.Duration
            : FirstLeg.Delay + FirstLeg.Duration;

    public static CounterFlightPlan NoRoute(
        CounterPlacement start,
        CounterPlacement end,
        float startDelay
    ) =>
        new(new CounterFlightLeg(start, end, 0f, startDelay, 0f), null, startDelay, IsValid: false);
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterUnderpassSegment(
    CounterPlacement From,
    CounterPlacement To,
    float StartTime,
    float Duration,
    float ArcHeight
)
{
    public CounterPlacement From { get; } = From;

    public CounterPlacement To { get; } = To;

    public float StartTime { get; } = StartTime;

    public float Duration { get; } = Duration;

    public float ArcHeight { get; } = ArcHeight;

    public float EndTime => StartTime + Duration;
}

[StructLayout(LayoutKind.Auto)]
public readonly record struct CounterUpperLiftTrack(
    CounterPlacement Before,
    CounterPlacement Held,
    CounterPlacement After
)
{
    public CounterPlacement Before { get; } = Before;

    public CounterPlacement Held { get; } = Held;

    public CounterPlacement After { get; } = After;
}

public sealed class CounterUnderpassPlan
{
    public CounterUnderpassPlan(
        bool isValid,
        float liftDuration,
        float slideEndTime,
        float settleDuration,
        IReadOnlyList<CounterUnderpassSegment> incomingSegments,
        IReadOnlyList<CounterUpperLiftTrack> upperTracks,
        bool isStagedReveal = false,
        bool isDeferredTargetReveal = false
    )
    {
        IsValid = isValid;
        LiftDuration = liftDuration;
        SlideEndTime = slideEndTime;
        SettleDuration = settleDuration;
        IncomingSegments = incomingSegments;
        UpperTracks = upperTracks;
        IsStagedReveal = isStagedReveal;
        IsDeferredTargetReveal = isDeferredTargetReveal;
    }

    public bool IsValid { get; }

    public bool IsStagedReveal { get; }

    public bool IsDeferredTargetReveal { get; }

    public float LiftDuration { get; }

    public float SlideEndTime { get; }

    public float SettleDuration { get; }

    public float TotalDuration => SlideEndTime + SettleDuration;

    public IReadOnlyList<CounterUnderpassSegment> IncomingSegments { get; }

    public IReadOnlyList<CounterUpperLiftTrack> UpperTracks { get; }
}

public static partial class CounterFlightPlanner
{
    public const float DirectScanDuration = 0.32f;

    public const float DefaultScanLift = 0.12f;

    public const float HardFlightCeilingUp = 0.42f;

    public const float MaxLiftAboveObstacle = 0.24f;

    public const float UnderpassLiftDuration = 0.11f;

    public const float UnderpassExtraClearance = 0.003f;

    public const float UnderpassMinSlideDuration = 0.18f;

    public const float UnderpassMaxSlideDuration = 0.28f;

    public const float UnderpassSlideSpeed = 0.85f;

    public const float UnderpassMaxSlideArc = 0.0015f;

    public const float UnderpassMaxLowHeight = 0.04f;

    public const float UnderpassSettleDuration = 0.08f;

    public const float UnderpassMinCeilingClearance = 0.002f;

    private const float VerticalLeg1Duration = 0.10f;

    private const float VerticalLeg2Duration = 0.26f;

    private const float DetourLeg1Duration = 0.12f;

    private const float DetourLeg2Duration = 0.24f;

    private const float DetourLeg1Lift = 0.04f;

    private const float VerticalClearance = 0.025f;

    private const float PreferredMaxLiftUp = 0.24f;

    private const float FlightPropLateralMargin = 0.004f;

    private const int ValidationSamples = 48;

    /// <summary>Plans a collision-free, ceiling-capped scan flight and the reflow delay.</summary>
    public static CounterFlightPlan PlanScanFlight(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> obstacles,
        float startDelay = 0f,
        bool inserted = false,
        CounterSurface? surface = null
    )
    {
        float directLift = inserted ? 0f : DefaultScanLift;
        var direct = new CounterFlightLeg(start, end, DirectScanDuration, startDelay, directLift);
        if (
            (obstacles.Count == 0 && (surface is null || surface.Obstacles.Count == 0))
            || IsLegClear(direct, obstacles, surface, includePivotEnvelope: true)
        )
        {
            return new CounterFlightPlan(direct, null, startDelay + DirectScanDuration);
        }

        if (inserted)
        {
            return PlanLowInsertedFallback(start, end, obstacles, surface, startDelay);
        }

        return PlanObstructedScanFlight(start, end, direct, obstacles, surface, startDelay);
    }

    private static CounterFlightPlan PlanObstructedScanFlight(
        CounterPlacement start,
        CounterPlacement end,
        CounterFlightLeg direct,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float startDelay
    )
    {
        float blockingTop = MaxBlockingTop(direct, obstacles, surface);
        float clearHeight = MathF.Min(
            HardFlightCeilingUp - 0.02f,
            MathF.Max(MathF.Max(start.BaseUp, end.BaseUp), blockingTop + VerticalClearance)
        );
        bool tryDetourFirst = clearHeight > PreferredMaxLiftUp;
        if (
            tryDetourFirst
            && TryPlanHorizontalDetour(start, end, obstacles, surface, startDelay, out var horiz)
        )
        {
            return horiz;
        }

        if (
            TryPlanVerticalLiftOver(
                start,
                end,
                obstacles,
                surface,
                startDelay,
                clearHeight,
                blockingTop,
                out var vertical
            )
            || (
                !tryDetourFirst
                && TryPlanHorizontalDetour(start, end, obstacles, surface, startDelay, out vertical)
            )
        )
        {
            return vertical;
        }

        float cappedClear = MathF.Min(
            HardFlightCeilingUp - 0.02f,
            MathF.Max(clearHeight, MaxObstacleTop(obstacles, surface) + VerticalClearance)
        );
        return
            cappedClear > clearHeight + 0.001f
            && TryPlanVerticalLiftOver(
                start,
                end,
                obstacles,
                surface,
                startDelay,
                cappedClear,
                blockingTop,
                out var cappedVertical
            )
            ? cappedVertical
            : CounterFlightPlan.NoRoute(start, end, startDelay);
    }

    /// <summary>
    /// Validates a vertical reveal column directly above <paramref name="target"/> and returns the
    /// highest safe reveal height up to <paramref name="preferredRevealHeight"/>.
    /// </summary>
    public static bool TryComputeVerticalRevealHeight(
        CounterPlacement target,
        float preferredRevealHeight,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        out float safeRevealHeight
    )
    {
        Span<float> heights = [preferredRevealHeight, 0.12f, 0.08f, 0.04f, 0f];
        CounterBox3D targetBox = RestingBox(target);
        for (int i = 0; i < heights.Length; i++)
        {
            float h = MathF.Min(preferredRevealHeight, heights[i]);
            CounterBox3D column = new(
                targetBox.MinX,
                targetBox.MaxX,
                targetBox.MinY,
                targetBox.MaxY,
                targetBox.MinUp,
                targetBox.MaxUp + h
            );
            if (!HitsObstacleOrProp(column, obstacles, surface))
            {
                safeRevealHeight = h;
                return true;
            }
        }

        safeRevealHeight = 0f;
        return false;
    }

    private static CounterFlightPlan PlanLowInsertedFallback(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float startDelay
    )
    {
        if (
            TryPlanHorizontalDetour(
                start,
                end,
                obstacles,
                surface,
                startDelay,
                out var lowDetour,
                leg1Lift: 0f,
                leg2Lift: UnderpassMaxSlideArc
            )
        )
        {
            return lowDetour;
        }

        var lowDirect = new CounterFlightLeg(
            start,
            end,
            DirectScanDuration,
            startDelay,
            UnderpassMaxSlideArc
        );
        if (IsLegClear(lowDirect, obstacles, surface, includePivotEnvelope: true))
        {
            return new CounterFlightPlan(lowDirect, null, startDelay + DirectScanDuration);
        }

        return CounterFlightPlan.NoRoute(start, end, startDelay);
    }

    private static bool TryPlanVerticalLiftOver(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float startDelay,
        float clearHeight,
        float blockingTop,
        out CounterFlightPlan plan
    )
    {
        float requiredLift = ComputeRequiredOverflightLift(
            start,
            end,
            obstacles,
            surface,
            clearHeight,
            blockingTop + VerticalClearance,
            blockingTop
        );
        plan = BuildVerticalPlan(start, end, startDelay, clearHeight, requiredLift);
        return PeakBaseHeight(plan) <= HardFlightCeilingUp + 0.001f
            && IsLegClear(plan.FirstLeg, obstacles, surface, includePivotEnvelope: true)
            && plan.SecondLeg is { } second
            && IsLegClear(second, obstacles, surface, includePivotEnvelope: true);
    }

    private static CounterFlightPlan BuildVerticalPlan(
        CounterPlacement start,
        CounterPlacement end,
        float startDelay,
        float clearHeight,
        float leg2Lift
    )
    {
        CounterPlacement waypoint = start.AtBase(clearHeight);
        var leg1 = new CounterFlightLeg(start, waypoint, VerticalLeg1Duration, startDelay, 0f);
        var leg2 = new CounterFlightLeg(
            waypoint,
            end,
            VerticalLeg2Duration,
            startDelay + VerticalLeg1Duration,
            leg2Lift
        );
        return new CounterFlightPlan(leg1, leg2, leg2.Delay + leg2.Duration);
    }

    private static float ComputeRequiredOverflightLift(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float clearHeight,
        float targetBaseUp,
        float blockingTop
    )
    {
        float maxLift = ComputeCappedLift(clearHeight, end.BaseUp, blockingTop);
        float requiredLift = MathF.Min(maxLift, MathF.Max(DefaultScanLift, clearHeight));
        var probe = new CounterFlightLeg(
            start.AtBase(clearHeight),
            end,
            VerticalLeg2Duration,
            0f,
            requiredLift
        );
        for (int step = 1; step < ValidationSamples; step++)
        {
            float num = (float)step / ValidationSamples;
            float parabola = 4f * num * (1f - num);
            if (parabola < 0.35f)
            {
                continue;
            }

            CounterBox3D sample = SampleLeg(
                probe,
                num * VerticalLeg2Duration,
                default,
                includePivotEnvelope: true
            );
            float maxHitTop = HighestHorizontalOverlapTop(sample, obstacles, surface);
            if (maxHitTop <= 0f)
            {
                continue;
            }

            float eased = EaseOutCubic(num);
            float baselineUp = clearHeight * (1f - eased) + end.BaseUp * eased;
            float neededBase = MathF.Max(targetBaseUp, maxHitTop + VerticalClearance);
            float neededLift = (neededBase - baselineUp) / parabola;
            if (neededLift > requiredLift)
            {
                requiredLift = MathF.Min(maxLift, neededLift);
            }
        }

        return requiredLift;
    }

    private static float ComputeCappedLift(float clearHeight, float endBaseUp, float blockingTop)
    {
        float obstacleCeiling = blockingTop + MaxLiftAboveObstacle;
        float ceiling = MathF.Min(HardFlightCeilingUp, obstacleCeiling);
        float maxLift = float.PositiveInfinity;
        for (int step = 1; step < ValidationSamples; step++)
        {
            float num = (float)step / ValidationSamples;
            float parabola = 4f * num * (1f - num);
            if (parabola < 1e-4f)
            {
                continue;
            }

            float eased = EaseOutCubic(num);
            float baseline = clearHeight * (1f - eased) + endBaseUp * eased;
            float allowed = (ceiling - baseline) / parabola;
            if (allowed < maxLift)
            {
                maxLift = allowed;
            }
        }

        return float.IsFinite(maxLift) ? MathF.Max(0f, maxLift) : 0f;
    }

    private static float PeakBaseHeight(CounterFlightPlan plan)
    {
        float peak = PeakLegBaseHeight(plan.FirstLeg);
        if (plan.SecondLeg is { } second)
        {
            peak = MathF.Max(peak, PeakLegBaseHeight(second));
        }

        return peak;
    }

    private static float PeakLegBaseHeight(CounterFlightLeg leg) =>
        PeakLegBaseHeight(leg.From.BaseUp, leg.To.BaseUp, leg.Lift);

    private static float PeakLegBaseHeight(float fromUp, float toUp, float lift)
    {
        float maxBase = MathF.Max(fromUp, toUp);
        for (int step = 1; step < ValidationSamples; step++)
        {
            float num = (float)step / ValidationSamples;
            float eased = EaseOutCubic(num);
            float baseUp = fromUp + (toUp - fromUp) * eased + lift * 4f * num * (1f - num);
            if (baseUp > maxBase)
            {
                maxBase = baseUp;
            }
        }

        return maxBase;
    }

    private static bool TryPlanHorizontalDetour(
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float startDelay,
        out CounterFlightPlan plan,
        float leg1Lift = DetourLeg1Lift,
        float leg2Lift = DefaultScanLift
    )
    {
        CounterZoneBounds zone = ResolveDetourBounds(surface);
        float halfW = MathF.Max(start.FootprintW, end.FootprintW) * 0.5f;
        float halfD = MathF.Max(start.FootprintD, end.FootprintD) * 0.5f;
        float minX = zone.MinX + halfW + 0.001f;
        float maxX = zone.MaxX - halfW - 0.001f;
        float minY = zone.MinY + halfD + 0.001f;
        float maxY = zone.MaxY - halfD - 0.001f;
        if (minX > maxX || minY > maxY)
        {
            plan = default;
            return false;
        }

        var candidates = new List<(float X, float Y)>(28);
        CollectDetourWaypoints(
            start,
            end,
            surface,
            new CounterZoneBounds(minX, maxX, minY, maxY),
            halfW,
            halfD,
            candidates
        );
        if (
            TryFirstClearDetour(
                candidates,
                start,
                end,
                obstacles,
                surface,
                startDelay,
                start.BaseUp,
                leg1Lift,
                leg2Lift,
                out plan
            )
        )
        {
            return true;
        }

        float elevatedUp = MathF.Min(
            HardFlightCeilingUp - 0.04f,
            MathF.Max(MathF.Max(start.BaseUp, end.BaseUp), 0.19f)
        );
        return leg1Lift > 0f
            && TryFirstClearDetour(
                candidates,
                start,
                end,
                obstacles,
                surface,
                startDelay,
                elevatedUp,
                0.03f,
                0.03f,
                out plan
            );
    }

    private static bool TryFirstClearDetour(
        List<(float X, float Y)> candidates,
        CounterPlacement start,
        CounterPlacement end,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float startDelay,
        float waypointBaseUp,
        float leg1Lift,
        float leg2Lift,
        out CounterFlightPlan plan
    )
    {
        // Waypoints in this pass differ only in position and yaw. Their base heights share
        // the same two vertical profiles, so validate the ceiling once for the whole pass.
        float peak = MathF.Max(
            PeakLegBaseHeight(start.BaseUp, waypointBaseUp, leg1Lift),
            PeakLegBaseHeight(waypointBaseUp, end.BaseUp, leg2Lift)
        );
        if (!(peak <= HardFlightCeilingUp + 0.001f))
        {
            plan = default;
            return false;
        }

        for (int i = 0; i < candidates.Count; i++)
        {
            if (
                TryBuildDetourPair(
                    start,
                    end,
                    candidates[i],
                    obstacles,
                    surface,
                    startDelay,
                    waypointBaseUp,
                    leg1Lift,
                    leg2Lift,
                    out plan
                )
            )
            {
                return true;
            }
        }

        plan = default;
        return false;
    }

    private static void CollectDetourWaypoints(
        CounterPlacement start,
        CounterPlacement end,
        CounterSurface? surface,
        CounterZoneBounds bounds,
        float halfW,
        float halfD,
        List<(float X, float Y)> target
    )
    {
        float sx = Clamp(start.CenterX, bounds.MinX, bounds.MaxX);
        float sy = Clamp(start.CenterY, bounds.MinY, bounds.MaxY);
        float ex = Clamp(end.CenterX, bounds.MinX, bounds.MaxX);
        float ey = Clamp(end.CenterY, bounds.MinY, bounds.MaxY);
        float mx = Clamp((start.CenterX + end.CenterX) * 0.5f, bounds.MinX, bounds.MaxX);
        AddDetourPoint(target, sx, ey);
        AddDetourPoint(target, ex, sy);
        AddDetourPoint(target, sx, bounds.MaxY);
        AddDetourPoint(target, sx, bounds.MinY);
        AddDetourPoint(target, ex, bounds.MaxY);
        AddDetourPoint(target, ex, bounds.MinY);
        AddDetourPoint(
            target,
            sx,
            Clamp((bounds.MaxY + end.CenterY) * 0.5f, bounds.MinY, bounds.MaxY)
        );
        AddDetourPoint(
            target,
            sx,
            Clamp((bounds.MinY + end.CenterY) * 0.5f, bounds.MinY, bounds.MaxY)
        );
        AddDetourPoint(target, mx, bounds.MaxY);
        AddDetourPoint(target, mx, bounds.MinY);
        if (surface is not null)
        {
            CollectSurfaceDetourWaypoints(start, end, surface, bounds, halfW, halfD, target);
        }
    }

    private static void CollectSurfaceDetourWaypoints(
        CounterPlacement start,
        CounterPlacement end,
        CounterSurface surface,
        CounterZoneBounds bounds,
        float halfW,
        float halfD,
        List<(float X, float Y)> target
    )
    {
        float gx = Clamp(surface.GoodsAnchor.X, bounds.MinX, bounds.MaxX);
        float gy = Clamp(surface.GoodsAnchor.Y, bounds.MinY, bounds.MaxY);
        float bx = Clamp(surface.BaggingAnchor.X, bounds.MinX, bounds.MaxX);
        float by = Clamp(surface.BaggingAnchor.Y, bounds.MinY, bounds.MaxY);
        float ey = Clamp(end.CenterY, bounds.MinY, bounds.MaxY);
        AddDetourPoint(target, gx, gy);
        AddDetourPoint(target, bx, by);
        AddDetourPoint(target, gx, ey);
        AddDetourPoint(target, gx, Clamp(start.CenterY, bounds.MinY, bounds.MaxY));

        float padX = halfW + FlightPropLateralMargin + 0.008f;
        float padY = halfD + FlightPropLateralMargin + 0.008f;
        IReadOnlyList<CounterPropObstacle> props = surface.Obstacles;
        for (int i = 0; i < props.Count; i++)
        {
            CounterPropObstacle prop = props[i];
            if (prop.MaxUp <= PreferredMaxLiftUp)
            {
                continue;
            }

            float lx = Clamp(prop.MinX - padX, bounds.MinX, bounds.MaxX);
            float rx = Clamp(prop.MaxX + padX, bounds.MinX, bounds.MaxX);
            float pyHigh = Clamp(prop.MaxY + padY, bounds.MinY, bounds.MaxY);
            float pyLow = Clamp(prop.MinY - padY, bounds.MinY, bounds.MaxY);
            AddDetourPoint(target, lx, ey);
            AddDetourPoint(target, rx, ey);
            AddDetourPoint(target, lx, pyHigh);
            AddDetourPoint(target, rx, pyHigh);
            AddDetourPoint(target, lx, pyLow);
            AddDetourPoint(target, rx, pyLow);
        }
    }

    private static void AddDetourPoint(List<(float X, float Y)> target, float x, float y)
    {
        for (int i = 0; i < target.Count; i++)
        {
            if (MathF.Abs(target[i].X - x) < 0.005f && MathF.Abs(target[i].Y - y) < 0.005f)
            {
                return;
            }
        }

        target.Add((x, y));
    }

    private static bool TryBuildDetourPair(
        CounterPlacement start,
        CounterPlacement end,
        (float X, float Y) point,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        float startDelay,
        float waypointBaseUp,
        float leg1Lift,
        float leg2Lift,
        out CounterFlightPlan plan
    )
    {
        Span<CounterPlacement> waypoints =
        [
            end.AtCenter(point.X, point.Y).AtBase(waypointBaseUp),
            start.AtCenter(point.X, point.Y).AtBase(waypointBaseUp),
        ];
        for (int wi = 0; wi < waypoints.Length; wi++)
        {
            CounterPlacement waypoint = waypoints[wi];
            var leg1 = new CounterFlightLeg(
                start,
                waypoint,
                DetourLeg1Duration,
                startDelay,
                leg1Lift
            );
            var leg2 = new CounterFlightLeg(
                waypoint,
                end,
                DetourLeg2Duration,
                startDelay + DetourLeg1Duration,
                leg2Lift
            );
            if (
                IsLegClear(leg1, obstacles, surface, includePivotEnvelope: true)
                && IsLegClear(leg2, obstacles, surface, includePivotEnvelope: true)
            )
            {
                plan = new CounterFlightPlan(leg1, leg2, leg2.Delay + leg2.Duration);
                return true;
            }
        }

        plan = default;
        return false;
    }

    private static CounterZoneBounds ResolveDetourBounds(CounterSurface? surface) =>
        surface?.SupportBounds
        ?? new CounterZoneBounds(
            MathF.Min(CounterZoneBounds.Unscanned.MinX, CounterZoneBounds.Bagging.MinX),
            MathF.Max(CounterZoneBounds.Unscanned.MaxX, CounterZoneBounds.Bagging.MaxX),
            MathF.Min(CounterZoneBounds.Unscanned.MinY, CounterZoneBounds.Bagging.MinY),
            MathF.Max(CounterZoneBounds.Unscanned.MaxY, CounterZoneBounds.Bagging.MaxY)
        );

    private static bool IsLegClear(
        CounterFlightLeg leg,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface,
        bool includePivotEnvelope
    )
    {
        // Detour legs often share a blocked endpoint. Check the endpoints before sampling the arc.
        CounterBox3D start = RestingBox(leg.From);
        CounterBox3D end = RestingBox(leg.To);
        if (
            HitsObstacleOrProp(start, obstacles, surface)
            || HitsObstacleOrProp(end, obstacles, surface)
        )
        {
            return false;
        }

        for (int step = 8; step < ValidationSamples; step += 8)
        {
            float time = leg.Delay + leg.Duration * ((float)step / ValidationSamples);
            if (
                HitsObstacleOrProp(
                    SampleLeg(leg, time, default, includePivotEnvelope),
                    obstacles,
                    surface
                )
            )
            {
                return false;
            }
        }

        for (int step = 1; step < ValidationSamples; step++)
        {
            if (step % 8 == 0)
            {
                continue;
            }

            float time = leg.Delay + leg.Duration * ((float)step / ValidationSamples);
            CounterBox3D moving = SampleLeg(leg, time, default, includePivotEnvelope);
            // Sweep the steep endpoint intervals where a sample can skip over thin goods.
            if (step == 1)
            {
                moving = UnionBox(start, moving);
            }
            else if (step == ValidationSamples - 1)
            {
                moving = UnionBox(moving, end);
            }

            if (HitsObstacleOrProp(moving, obstacles, surface))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HitsObstacleOrProp(
        CounterBox3D moving,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface
    )
    {
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (moving.Intersects(RestingBox(obstacles[i])))
            {
                return true;
            }
        }

        return surface is not null
            && surface.IntersectsAnyObstacle(moving, FlightPropLateralMargin);
    }

    private static float MaxBlockingTop(
        CounterFlightLeg leg,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface
    )
    {
        float maxTop = 0f;
        for (int step = 0; step <= ValidationSamples; step++)
        {
            float time = leg.Delay + leg.Duration * ((float)step / ValidationSamples);
            CounterBox3D moving = SampleLeg(leg, time, default, includePivotEnvelope: true);
            for (int i = 0; i < obstacles.Count; i++)
            {
                CounterBox3D box = RestingBox(obstacles[i]);
                if (moving.Intersects(box) && box.MaxUp > maxTop)
                {
                    maxTop = box.MaxUp;
                }
            }

            if (surface is not null)
            {
                IReadOnlyList<CounterPropObstacle> props = surface.Obstacles;
                for (int i = 0; i < props.Count; i++)
                {
                    CounterPropObstacle prop = props[i];
                    if (
                        prop.MaxUp > maxTop
                        && prop.Intersects(
                            moving,
                            FlightPropLateralMargin,
                            surface.VerticalClearance
                        )
                    )
                    {
                        maxTop = prop.MaxUp;
                    }
                }
            }
        }

        return maxTop;
    }

    private static float HighestHorizontalOverlapTop(
        CounterBox3D sample,
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface
    )
    {
        float maxTop = 0f;
        for (int i = 0; i < obstacles.Count; i++)
        {
            CounterBox3D box = RestingBox(obstacles[i]);
            bool overlaps2D =
                MathF.Min(sample.MaxX, box.MaxX) - MathF.Max(sample.MinX, box.MinX) > 0.0001f
                && MathF.Min(sample.MaxY, box.MaxY) - MathF.Max(sample.MinY, box.MinY) > 0.0001f;
            if (overlaps2D && box.MaxUp > maxTop)
            {
                maxTop = box.MaxUp;
            }
        }

        if (surface is not null)
        {
            float propTop = surface.MaxObstacleTopInFootprint(
                new CounterZoneBounds(sample.MinX, sample.MaxX, sample.MinY, sample.MaxY),
                FlightPropLateralMargin
            );
            if (propTop > maxTop)
            {
                maxTop = propTop;
            }
        }

        return maxTop;
    }

    private static float MaxObstacleTop(
        IReadOnlyList<CounterPlacement> obstacles,
        CounterSurface? surface
    )
    {
        float maxTop = 0f;
        for (int i = 0; i < obstacles.Count; i++)
        {
            if (obstacles[i].TopUp > maxTop)
            {
                maxTop = obstacles[i].TopUp;
            }
        }

        if (surface is not null)
        {
            IReadOnlyList<CounterPropObstacle> props = surface.Obstacles;
            for (int i = 0; i < props.Count; i++)
            {
                if (props[i].MaxUp > maxTop && props[i].MaxUp <= HardFlightCeilingUp)
                {
                    maxTop = props[i].MaxUp;
                }
            }
        }

        return maxTop;
    }
}
