using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.VisualRendering.Portals;

[StructLayout(LayoutKind.Auto)]
public readonly record struct VisibilityBox(Vector3 Min, Vector3 Max)
{
    public Vector3 Min { get; } = Min;
    public Vector3 Max { get; } = Max;
    public Vector3 Center => (Min + Max) * 0.5f;
    public Vector3 Extents => (Max - Min) * 0.5f;

    public float Support(Plane plane) =>
        Plane.DotCoordinate(plane, Center) + Vector3.Dot(Vector3.Abs(plane.Normal), Extents);

    public float DistanceSquared(Vector3 point) =>
        Vector3.DistanceSquared(point, Vector3.Clamp(point, Min, Max));
}

public static class VisibilityGeometry
{
    public const float Margin = 0.3f;

    public static bool Intersects(ReadOnlySpan<Plane> planes, VisibilityBox box, float margin)
    {
        foreach (Plane plane in planes)
        {
            if (box.Support(plane) < -margin)
            {
                return false;
            }
        }

        return true;
    }

    public static bool LightIntersects(
        ReadOnlySpan<Plane> planes,
        Vector3 origin,
        float range,
        Vector3 direction,
        float halfAngle,
        float margin
    )
    {
        float radius = range * MathF.Tan(halfAngle);
        bool spot =
            halfAngle > 0f
            && halfAngle < MathF.PI / 2f
            && MathF.Abs(direction.LengthSquared() - 1f) < 0.001f;
        foreach (Plane plane in planes)
        {
            float apex = Plane.DotCoordinate(plane, origin);
            if (apex + range < -margin)
            {
                return false;
            }

            float facing = Vector3.Dot(plane.Normal, direction);
            if (
                spot
                && MathF.Max(
                    apex,
                    apex + range * facing + radius * MathF.Sqrt(MathF.Max(0f, 1f - facing * facing))
                ) < -margin
            )
            {
                return false;
            }
        }

        return true;
    }

    public static bool DirectionalShadowIntersects(
        ReadOnlySpan<Plane> planes,
        VisibilityBox caster,
        Vector3 direction,
        float receiverFloor
    )
    {
        if (!(direction.Y < -0.1f) || !float.IsFinite(receiverFloor))
        {
            return true;
        }

        Vector3 displacement =
            direction * MathF.Max(0f, (caster.Max.Y - receiverFloor) / -direction.Y);
        foreach (Plane plane in planes)
        {
            if (
                caster.Support(plane) + MathF.Max(0f, Vector3.Dot(plane.Normal, displacement))
                < -Margin
            )
            {
                return false;
            }
        }

        return true;
    }

    public static bool LocalShadowIntersects(
        ReadOnlySpan<Plane> planes,
        VisibilityBox caster,
        Vector3 light,
        float range
    )
    {
        if (caster.DistanceSquared(light) > range * range)
        {
            return false;
        }

        Vector3 offset = caster.Center - light;
        float distance = offset.Length();
        float radius = caster.Extents.Length();
        if (!(distance > radius + 0.01f))
        {
            return true;
        }

        Vector3 axis = offset / distance;
        float sin = radius / distance;
        float cos = MathF.Sqrt(1f - sin * sin);
        foreach (Plane plane in planes)
        {
            float facing = Math.Clamp(Vector3.Dot(plane.Normal, axis), -1f, 1f);
            float support =
                facing >= cos ? 1f : facing * cos + MathF.Sqrt(1f - facing * facing) * sin;
            if (
                Plane.DotCoordinate(plane, light)
                    + (support >= 0f ? range : distance - radius) * support
                < -Margin
            )
            {
                return false;
            }
        }

        return true;
    }
}
