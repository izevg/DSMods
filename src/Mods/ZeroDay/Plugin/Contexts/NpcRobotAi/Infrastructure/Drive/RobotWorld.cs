using System;
using System.Diagnostics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal interface IRobotWorld
{
    float TimeSeconds { get; }

    int FrameCount { get; }

    long GetTimestamp();

    void Unpark(RobotVac robot);

    void Skip(RobotVac robot, Vector3 position);

    BoxCollider? GetCollider(RobotVac robot);

    Vector3 GetPosition(RobotVac robot);

    void SetPosition(RobotVac robot, Vector3 position);

    Quaternion GetRotation(RobotVac robot);

    void SetRotation(RobotVac robot, Quaternion rotation);

    Vector3 GetExitPoint(RobotVac robot);

    void GetParkPose(RobotVac robot, out Vector3 park, out Quaternion rotation);

    float FloorAt(RobotVac robot, Vector3 position, float fallback);

    bool CanRoll(
        RobotVac robot,
        Vector3 from,
        Vector3 to,
        bool dockLane,
        bool allowOffGridStart = false,
        bool hasJoinTarget = false,
        Vector3 joinTarget = default
    );

    bool IsWalkablePosition(RobotVac robot, Vector3 position);

    bool IsDockActive(RobotVac robot);

    bool CanTraverseLookahead(RobotVac robot, Vector3 from, Vector3 to, bool dockLane);

    bool InDockLane(RobotVac robot, Vector3 position);

    bool HasCleanableDirtUnderBrush(RobotVac robot, float minDirt);

    bool TryGetInjectedFloorGrid(RobotVac robot, out RobotFloorGrid? grid, out bool buildPending);

    bool IsValidSavedPose(RobotVac robot, Vector3 savedPos);

    bool TryRecoverInvalidPose(RobotVac robot, Vector3 invalidPos, out Vector3 repairedPos);
}

internal static class RobotWorld
{
    internal static IRobotWorld Current { get; private set; } = new UnityRobotWorld();

    internal static IDisposable UseForTest(IRobotWorld world)
    {
        IRobotWorld previous = Current;
        Current = world;
        return new Scope(previous);
    }

    private sealed class Scope(IRobotWorld previous) : IDisposable
    {
        public void Dispose() => Current = previous;
    }

    private sealed class UnityRobotWorld : IRobotWorld
    {
        public float TimeSeconds => Time.time;

        public int FrameCount => Time.frameCount;

        public long GetTimestamp() => Stopwatch.GetTimestamp();

        public void Unpark(RobotVac robot) => robot.Unpark();

        public void Skip(RobotVac robot, Vector3 position) => robot.Skip(position);

        public BoxCollider? GetCollider(RobotVac robot) => robot.GetComponent<BoxCollider>();

        public Vector3 GetPosition(RobotVac robot) => robot.transform.position;

        public void SetPosition(RobotVac robot, Vector3 position) =>
            robot.transform.position = position;

        public Quaternion GetRotation(RobotVac robot) => robot.transform.rotation;

        public void SetRotation(RobotVac robot, Quaternion rotation) =>
            robot.transform.rotation = rotation;

        public Vector3 GetExitPoint(RobotVac robot) => robot.ExitPoint;

        public void GetParkPose(RobotVac robot, out Vector3 park, out Quaternion rotation) =>
            robot.ParkPose(out park, out rotation);

        public float FloorAt(RobotVac robot, Vector3 position, float fallback) =>
            RobotClearance.TryFloorHeight(robot, position, out float surfaceY)
                ? surfaceY
                : fallback;

        public bool CanRoll(
            RobotVac robot,
            Vector3 from,
            Vector3 to,
            bool dockLane,
            bool allowOffGridStart = false,
            bool hasJoinTarget = false,
            Vector3 joinTarget = default
        ) =>
            RobotClearance.CanRoll(
                robot,
                from,
                to,
                dockLane,
                allowOffGridStart,
                hasJoinTarget,
                joinTarget
            );

        public bool IsWalkablePosition(RobotVac robot, Vector3 position) =>
            RobotFloorMap.IsPointWalkable(robot, position);

        public bool IsDockActive(RobotVac robot) =>
            robot.dock == null || robot.dock.gameObject.activeInHierarchy;

        public bool CanTraverseLookahead(RobotVac robot, Vector3 from, Vector3 to, bool dockLane) =>
            RobotFloorMap.CanTraverseLookahead(robot, from, to, dockLane);

        public bool InDockLane(RobotVac robot, Vector3 position) =>
            RobotReturn.InDockLane(robot, position);

        public bool HasCleanableDirtUnderBrush(RobotVac robot, float minDirt) =>
            RobotFloorMap.HasCleanableDirtUnderBrush(robot, minDirt);

        public bool TryGetInjectedFloorGrid(
            RobotVac robot,
            out RobotFloorGrid? grid,
            out bool buildPending
        )
        {
            grid = null;
            buildPending = false;
            return false;
        }

        public bool IsValidSavedPose(RobotVac robot, Vector3 savedPos)
        {
            if (robot.dock == null)
            {
                return true;
            }

            float floorY = PlanSpace.FloorY(robot.Level);
            if (Mathf.Abs(savedPos.y - floorY) > RobotDockGuard.MaxFlatFloorHeightError)
            {
                return false;
            }

            if (!RobotClearance.TryFloorHeight(floorY, savedPos, ignoreTransform: null, out _))
            {
                return false;
            }

            if (
                !RobotFloorMap.TryGetGrid(
                    robot,
                    out RobotFloorGrid? grid,
                    out _,
                    allowSync: true,
                    refreshDynamic: true
                )
                || grid == null
            )
            {
                return true;
            }

            Vector2 plan = PlanSpace.FromUnity(savedPos);
            return grid.IsPointWalkable(new Planar(plan.x, plan.y));
        }

        public bool TryRecoverInvalidPose(
            RobotVac robot,
            Vector3 invalidPos,
            out Vector3 repairedPos
        ) => RobotFloorMap.TryRecoverInvalidPose(robot, invalidPos, out repairedPos);
    }
}
