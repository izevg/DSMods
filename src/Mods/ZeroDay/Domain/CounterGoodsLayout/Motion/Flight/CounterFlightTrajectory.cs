using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

public static partial class CounterFlightPlanner
{
    /// <summary>Evaluates a flight plan's 3D AABB at an absolute time using the game's CounterMove easing.</summary>
    public static CounterBox3D SamplePlan(
        CounterFlightPlan plan,
        float time,
        (float X, float Y) localPivotOffset = default
    )
    {
        if (plan.SecondLeg is { } second && time >= second.Delay)
        {
            return SampleLeg(second, time, localPivotOffset, includePivotEnvelope: false);
        }

        return SampleLeg(plan.FirstLeg, time, localPivotOffset, includePivotEnvelope: false);
    }

    /// <summary>Evaluates a single CounterMove leg's 3D AABB at an absolute time.</summary>
    public static CounterBox3D SampleLeg(
        CounterFlightLeg leg,
        float time,
        (float X, float Y) localPivotOffset = default
    ) => SampleLeg(leg, time, localPivotOffset, includePivotEnvelope: false);

    private static CounterBox3D SampleLeg(
        CounterFlightLeg leg,
        float time,
        (float X, float Y) localPivotOffset,
        bool includePivotEnvelope
    )
    {
        if (time <= leg.Delay)
        {
            return RestingBox(leg.From);
        }

        if (time >= leg.Delay + leg.Duration)
        {
            return RestingBox(leg.To);
        }

        float num = (time - leg.Delay) / leg.Duration;
        float eased = EaseOutCubic(num);
        float arc = leg.Lift * 4f * num * (1f - num);

        float startYaw = leg.From.YawDeg;
        float deltaYaw = ShortestAngleDelta(startYaw, leg.To.YawDeg);
        float yaw = startYaw + deltaYaw * eased;

        (float footW, float footD, float height) = InterpolatedExtents(
            leg.From,
            leg.To,
            yaw,
            eased
        );
        float centerX = leg.From.CenterX + (leg.To.CenterX - leg.From.CenterX) * eased;
        float centerY = leg.From.CenterY + (leg.To.CenterY - leg.From.CenterY) * eased;
        float startCenterUp = leg.From.BaseUp + leg.From.Height * 0.5f;
        float endCenterUp = leg.To.BaseUp + leg.To.Height * 0.5f;
        float centerUp = startCenterUp + (endCenterUp - startCenterUp) * eased + arc;

        (float dx, float dy, float pivotPad) = ComputePivotAdjustment(
            leg.From,
            startYaw,
            deltaYaw,
            yaw,
            eased,
            localPivotOffset,
            includePivotEnvelope
        );
        centerX += dx;
        centerY += dy;

        float halfW = footW * 0.5f + pivotPad;
        float halfD = footD * 0.5f + pivotPad;
        float halfH = height * 0.5f;
        return new CounterBox3D(
            centerX - halfW,
            centerX + halfW,
            centerY - halfD,
            centerY + halfD,
            centerUp - halfH,
            centerUp + halfH
        );
    }

    private static (float Dx, float Dy, float Pad) ComputePivotAdjustment(
        CounterPlacement from,
        float startYaw,
        float deltaYaw,
        float yaw,
        float eased,
        (float X, float Y) localPivotOffset,
        bool includePivotEnvelope
    )
    {
        if (MathF.Abs(deltaYaw) <= 0.001f)
        {
            return (0f, 0f, 0f);
        }

        if (includePivotEnvelope)
        {
            float pad = MaxInFootprintPivotDrift(
                from.ItemWidth,
                from.ItemDepth,
                startYaw,
                startYaw + deltaYaw,
                yaw,
                eased
            );
            return (0f, 0f, pad);
        }

        if (localPivotOffset == default)
        {
            return (0f, 0f, 0f);
        }

        (float dx, float dy) = PivotDrift(
            localPivotOffset.X,
            localPivotOffset.Y,
            startYaw,
            startYaw + deltaYaw,
            yaw,
            eased
        );
        return (dx, dy, 0f);
    }

    internal static float ShortestAngleDelta(float fromDeg, float toDeg)
    {
        float delta = (toDeg - fromDeg) % 360f;
        if (delta > 180f)
        {
            delta -= 360f;
        }
        else if (delta < -180f)
        {
            delta += 360f;
        }

        return delta;
    }

    internal static float EaseQuintic(float num)
    {
        float t = Clamp(num, 0f, 1f);
        float t3 = t * t * t;
        return t3 * (t * (t * 6f - 15f) + 10f);
    }

    private static float EaseOutCubic(float num)
    {
        float inv = 1f - num;
        return 1f - inv * inv * inv;
    }

    private static float Clamp(float value, float min, float max) =>
        value < min ? min : (value > max ? max : value);
}
