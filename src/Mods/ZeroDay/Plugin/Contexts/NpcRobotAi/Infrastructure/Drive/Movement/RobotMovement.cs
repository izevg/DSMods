using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game.Cleaning;
using UnityEngine;
using Offset = System.Numerics.Vector3;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static partial class RobotDrive
{
    private const float ForwardSpeed = 0.30f;

    private const float ReverseSpeed = 0.15f;

    private const float TurnRateDegPerSecond = 160f;

    private static bool TryExecuteStep(
        RobotVac robot,
        RobotRuntime state,
        Vector3 from,
        Vector3 step,
        bool dockLane,
        float speed,
        float dt
    )
    {
        if (speed <= 0f)
        {
            return false;
        }

        bool hasJoinTarget = state.JoiningFloorGrid && robot.corner == 0 && robot.corners.Count > 0;
        Vector3 joinTarget = hasJoinTarget ? robot.corners[0] : default;

        if (
            !RobotWorld.Current.CanRoll(
                robot,
                from,
                step,
                dockLane,
                allowOffGridStart: state.JoiningFloorGrid,
                hasJoinTarget: hasJoinTarget,
                joinTarget: joinTarget
            )
        )
        {
            robot.waitT += dt;
            return true;
        }

        step.y = RobotWorld.Current.FloorAt(robot, step, from.y);
        RobotWorld.Current.SetPosition(robot, step);
        robot.waitT = 0f;
        if (robot.mode == RobotVac.Mode.Returning)
        {
            state.Progress.ObserveReturnProgress(new Planar(step.x, step.z));
        }

        if (!dockLane && RobotWorld.Current.IsWalkablePosition(robot, step))
        {
            state.JoiningFloorGrid = false;
            state.RecordSafePosition(step);
        }

        return false;
    }

    private static float Turn(RobotVac robot, Vector3 direction, bool reverse, float dt)
    {
        Vector3 look = reverse ? -direction : direction;
        Quaternion current = RobotWorld.Current.GetRotation(robot);
        Quaternion facing = LookRotationY(look);
        float angle = Quaternion.Angle(current, facing);
        if (angle > 0.0001f)
        {
            float step = Mathf.Min(1f, TurnRateDegPerSecond * dt / angle);
            float dot = Quaternion.Dot(current, facing);
            if (dot < 0f)
            {
                facing = new Quaternion(-facing.x, -facing.y, -facing.z, -facing.w);
            }

            Quaternion next = new(
                Mathf.Lerp(current.x, facing.x, step),
                Mathf.Lerp(current.y, facing.y, step),
                Mathf.Lerp(current.z, facing.z, step),
                Mathf.Lerp(current.w, facing.w, step)
            );
            float invLen =
                1f
                / Mathf.Sqrt(next.x * next.x + next.y * next.y + next.z * next.z + next.w * next.w);
            RobotWorld.Current.SetRotation(
                robot,
                new Quaternion(next.x * invLen, next.y * invLen, next.z * invLen, next.w * invLen)
            );
        }

        float cap = reverse ? ReverseSpeed : ForwardSpeed;
        return cap * Mathf.Clamp01(1f - (angle - 25f) / 55f);
    }

    private static Quaternion LookRotationY(Vector3 forward)
    {
        float yawRad = Mathf.Atan2(forward.x, forward.z);
        float half = yawRad * 0.5f;
        return new Quaternion(0f, Mathf.Sin(half), 0f, Mathf.Cos(half));
    }
}
