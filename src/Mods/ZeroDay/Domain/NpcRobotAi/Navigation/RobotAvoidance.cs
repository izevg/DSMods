using System;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public static class RobotAvoidance
{
    public const float FinalCornerReach = 0.04f;

    private const float DockLaneRadius = 0.14f;
    private const float DockExitRadius = 0.07f;
    private const float DockHeightTolerance = 0.25f;

    public static bool InDockLane(Vector3 fromPark, Vector3 exitFromPark)
    {
        Vector2 lane = new(exitFromPark.X, exitFromPark.Z);
        float lengthSquared = lane.LengthSquared();
        if (lengthSquared <= 0.0001f)
        {
            return false;
        }

        Vector2 position = new(fromPark.X, fromPark.Z);
        float fraction = Math.Clamp(Vector2.Dot(position, lane) / lengthSquared, 0f, 1f);
        Vector2 offset = position - lane * fraction;
        return offset.LengthSquared() <= DockLaneRadius * DockLaneRadius
            && MathF.Abs(fromPark.Y - exitFromPark.Y * fraction) <= DockHeightTolerance;
    }

    public static bool AtDockExit(Vector3 fromExit) =>
        WithinPlanarDistance(fromExit, DockExitRadius)
        && MathF.Abs(fromExit.Y) <= DockHeightTolerance;

    public static bool WithinPlanarDistance(Vector3 offset, float radius) =>
        offset.X * offset.X + offset.Z * offset.Z <= radius * radius;
}
