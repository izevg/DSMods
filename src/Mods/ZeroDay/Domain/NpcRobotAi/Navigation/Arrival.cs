using System;
using System.Numerics;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public static class Arrival
{
    public static bool AtWorkPoint(Vector3 offset, float tolerance) =>
        MathF.Abs(offset.Y) <= 0.35f && offset.LengthSquared() <= tolerance * tolerance;

    public static bool IsLocalStaffNudge(Vector3 offset) =>
        offset.X * offset.X + offset.Z * offset.Z >= 0.25f * 0.25f
        && offset.LengthSquared() <= 0.4f * 0.4f;

    public static bool AtQueuePoint(Vector3 offset, float tolerance)
    {
        // The game's regular arrival uses an extra 0.75 m for the snapped queue destination.
        float radius = tolerance + 0.75f;
        return MathF.Abs(offset.Y) <= 0.5f
            && offset.X * offset.X + offset.Z * offset.Z <= radius * radius;
    }
}
