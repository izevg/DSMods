using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterFlightPlanner
{
    /// <summary>
    /// Computes the union 3D AABB swept by a flight plan (including pivot rotation envelope).
    /// </summary>
    public static CounterBox3D ComputePlanSweptBox(CounterFlightPlan plan)
    {
        CounterBox3D swept = ComputeLegSweptBox(plan.FirstLeg);
        if (plan.SecondLeg is { } second)
        {
            swept = UnionBox(swept, ComputeLegSweptBox(second));
        }

        return swept;
    }

    /// <summary>Computes the union 3D AABB swept by a single flight leg.</summary>
    public static CounterBox3D ComputeLegSweptBox(CounterFlightLeg leg)
    {
        CounterBox3D swept = RestingBox(leg.From);
        for (int step = 1; step <= ValidationSamples; step++)
        {
            float time = leg.Delay + leg.Duration * ((float)step / ValidationSamples);
            swept = UnionBox(swept, SampleLeg(leg, time, default, includePivotEnvelope: true));
        }

        return swept;
    }

    private static CounterBox3D UnionBox(CounterBox3D a, CounterBox3D b) =>
        new(
            MathF.Min(a.MinX, b.MinX),
            MathF.Max(a.MaxX, b.MaxX),
            MathF.Min(a.MinY, b.MinY),
            MathF.Max(a.MaxY, b.MaxY),
            MathF.Min(a.MinUp, b.MinUp),
            MathF.Max(a.MaxUp, b.MaxUp)
        );

    /// <summary>Returns the static 3D AABB of a resting placement.</summary>
    public static CounterBox3D RestingBox(CounterPlacement placement)
    {
        CounterZoneBounds foot = placement.Footprint;
        return new CounterBox3D(
            foot.MinX,
            foot.MaxX,
            foot.MinY,
            foot.MaxY,
            placement.BaseUp,
            placement.TopUp
        );
    }

    private static (float FootW, float FootD, float Height) InterpolatedExtents(
        CounterPlacement from,
        CounterPlacement to,
        float yawDeg,
        float eased
    )
    {
        float itemW = from.ItemWidth;
        float itemD = from.ItemDepth;
        float itemH = from.ItemHeight;
        float localW;
        float height;
        if (from.OnEnd == to.OnEnd)
        {
            localW = from.OnEnd ? itemH : itemW;
            height = from.Height;
        }
        else
        {
            float rollRad = (from.OnEnd ? 90f * (1f - eased) : 90f * eased) * (MathF.PI / 180f);
            float rCos = MathF.Abs(MathF.Cos(rollRad));
            float rSin = MathF.Abs(MathF.Sin(rollRad));
            localW = itemW * rCos + itemH * rSin;
            height = itemW * rSin + itemH * rCos;
        }

        float yRad = yawDeg * (MathF.PI / 180f);
        float yCos = MathF.Abs(MathF.Cos(yRad));
        float ySin = MathF.Abs(MathF.Sin(yRad));
        return (localW * yCos + itemD * ySin, localW * ySin + itemD * yCos, height);
    }

    private static float MaxInFootprintPivotDrift(
        float itemW,
        float itemD,
        float yaw0,
        float yaw1,
        float yawT,
        float eased
    )
    {
        (float r0x, float r0y) = UnitDir(yaw0);
        (float r1x, float r1y) = UnitDir(yaw1);
        (float rtx, float rty) = UnitDir(yawT);
        float diffX = rtx - (r0x + (r1x - r0x) * eased);
        float diffY = rty - (r0y + (r1y - r0y) * eased);
        float scale = MathF.Sqrt(diffX * diffX + diffY * diffY);
        float radius = 0.5f * MathF.Sqrt(itemW * itemW + itemD * itemD);
        return scale * radius;
    }

    private static (float Dx, float Dy) PivotDrift(
        float localX,
        float localY,
        float yaw0,
        float yaw1,
        float yawT,
        float eased
    )
    {
        (float x0, float y0) = Rotate2D(localX, localY, yaw0);
        (float x1, float y1) = Rotate2D(localX, localY, yaw1);
        (float xt, float yt) = Rotate2D(localX, localY, yawT);
        return (xt - (x0 + (x1 - x0) * eased), yt - (y0 + (y1 - y0) * eased));
    }

    private static (float X, float Y) Rotate2D(float x, float y, float yawDeg)
    {
        float rad = yawDeg * (MathF.PI / 180f);
        float cos = MathF.Cos(rad);
        float sin = MathF.Sin(rad);
        return (x * cos - y * sin, x * sin + y * cos);
    }

    private static (float X, float Y) UnitDir(float yawDeg)
    {
        float rad = yawDeg * (MathF.PI / 180f);
        return (MathF.Cos(rad), MathF.Sin(rad));
    }
}
