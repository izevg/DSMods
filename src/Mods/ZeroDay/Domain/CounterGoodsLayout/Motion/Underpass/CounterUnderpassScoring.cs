using System;
using System.Collections.Generic;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterFlightPlanner
{
    private static bool TryComputeUpperBounds(
        CounterUpperLiftTrack[] tracks,
        out CounterZoneBounds bounds
    )
    {
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;
        for (int i = 0; i < tracks.Length; i++)
        {
            CounterZoneBounds f = tracks[i].Held.Footprint;
            if (f.MinX < minX)
                minX = f.MinX;
            if (f.MaxX > maxX)
                maxX = f.MaxX;
            if (f.MinY < minY)
                minY = f.MinY;
            if (f.MaxY > maxY)
                maxY = f.MaxY;
        }

        bounds = new CounterZoneBounds(minX, maxX, minY, maxY);
        return minX < maxX && minY < maxY;
    }

    private static CounterUnderpassPlan InvalidUnderpass(
        CounterPlacement start,
        CounterPlacement end,
        CounterUpperLiftTrack[] tracks
    )
    {
        var fallbackSeg = new CounterUnderpassSegment(
            start,
            end,
            UnderpassLiftDuration,
            UnderpassMinSlideDuration,
            0f
        );
        return new CounterUnderpassPlan(
            isValid: false,
            UnderpassLiftDuration,
            fallbackSeg.EndTime,
            UnderpassSettleDuration,
            [fallbackSeg],
            tracks
        );
    }

    private static float HorizontalPathLength(CounterUnderpassSegment[] segments)
    {
        float total = 0f;
        for (int i = 0; i < segments.Length; i++)
        {
            total += Distance2D(
                segments[i].From.CenterX,
                segments[i].From.CenterY,
                segments[i].To.CenterX,
                segments[i].To.CenterY
            );
        }

        return total;
    }

    private static float Distance2D(float ax, float ay, float bx, float by)
    {
        float dx = bx - ax;
        float dy = by - ay;
        return MathF.Sqrt(dx * dx + dy * dy);
    }
}
