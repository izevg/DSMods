using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using DojinshiShop.ZeroDay.Verification;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using Offset = System.Numerics.Vector3;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class RobotReplayFixtures
{
    internal const float Dt = 1f / 60f;

    internal const float InitialClockSeconds = 100f;

    internal static RobotFloorGrid BuildOpenFloorGrid(
        float originX,
        float originY,
        int width,
        int height
    )
    {
        var grid = new RobotFloorGrid(originX, originY, width, height);
        PopulateOpenFloor(grid);
        return grid;
    }

    internal static void PopulateOpenFloor(RobotFloorGrid grid)
    {
        grid.BeginStaticBuild();
        for (int cy = 0; cy < grid.Height; cy++)
        {
            for (int cx = 0; cx < grid.Width; cx++)
            {
                grid.SetFloorSupport(cx, cy, true);
            }
        }

        grid.FinalizeStaticErosion();
    }

    internal static void SeedBlock(DirtGrid grid, int bx, int by, float dirtValue)
    {
        int x0 = bx * DirtGrid.Block;
        int y0 = by * DirtGrid.Block;
        int x1 = Math.Min(grid.w, x0 + DirtGrid.Block);
        int y1 = Math.Min(grid.h, y0 + DirtGrid.Block);
        for (int cy = y0; cy < y1; cy++)
        {
            for (int cx = x0; cx < x1; cx++)
            {
                grid.Set(cx, cy, dirtValue);
            }
        }
    }

    internal static RobotVac CreateReplayRobot(
        DirtGrid grid,
        RobotVac.Mode mode,
        List<Vector3> corners
    )
    {
        var clean = FakeUnityObject.CreateLive<CleanSystem>();
        FakeUnityObject.SetField(
            clean,
            nameof(CleanSystem.grids),
            new Dictionary<string, DirtGrid>(StringComparer.Ordinal) { ["1F"] = grid }
        );
        var dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "1F" };
        var robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.sys = clean;
        robot.dock = dock;
        robot.mode = mode;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>(corners));
        FakeUnityObject.SetField(robot, nameof(RobotVac.skip), new Dictionary<int, float>());
        return robot;
    }

    internal sealed class TestRobotWorld(
        Vector3 initialPosition,
        Quaternion initialRotation,
        float initialTime,
        Func<Vector3, Vector3, bool> canRoll,
        RobotFloorGrid? injectedGrid = null,
        Vector3? parkPose = null,
        Quaternion? dockRotation = null,
        Vector3? exitPoint = null,
        bool buildPending = false,
        bool enforceGridEscapeInCanRoll = false,
        bool realDockLaneCheck = false,
        Func<long>? timestamp = null,
        bool dockActive = true
    ) : IRobotWorld
    {
        public bool BuildPending { get; set; } = buildPending;

        public bool DockActive { get; set; } = dockActive;

        public Vector3 Position { get; private set; } = initialPosition;

        public Quaternion Rotation { get; private set; } = initialRotation;

        public float TimeSeconds { get; private set; } = initialTime;

        public int FrameCount { get; private set; }

        public long GetTimestamp() => timestamp?.Invoke() ?? 0L;

        public void AdvanceFrame(float dt)
        {
            FrameCount++;
            TimeSeconds += dt;
        }

        public void Unpark(RobotVac robot) { }

        public void Skip(RobotVac robot, Vector3 position) =>
            ShippingRobotSkip.Invoke(robot, position);

        public BoxCollider? GetCollider(RobotVac robot) => null;

        public Vector3 GetPosition(RobotVac robot) => Position;

        public void SetPosition(RobotVac robot, Vector3 position) => Position = position;

        public Quaternion GetRotation(RobotVac robot) => Rotation;

        public void SetRotation(RobotVac robot, Quaternion rotation) => Rotation = rotation;

        public Vector3 GetExitPoint(RobotVac robot) => exitPoint ?? Position;

        public void GetParkPose(RobotVac robot, out Vector3 park, out Quaternion rotation)
        {
            park = parkPose ?? Position;
            rotation = dockRotation ?? Rotation;
        }

        public float FloorAt(RobotVac robot, Vector3 position, float fallback) => fallback;

        public bool CanRoll(
            RobotVac robot,
            Vector3 from,
            Vector3 to,
            bool dockLane,
            bool allowOffGridStart = false,
            bool hasJoinTarget = false,
            Vector3 joinTarget = default
        )
        {
            if (enforceGridEscapeInCanRoll && !dockLane && injectedGrid != null)
            {
                Vector2 f = PlanSpace.FromUnity(from);
                Vector2 t = PlanSpace.FromUnity(to);
                Planar fromPlan = new(f.x, f.y);
                Planar toPlan = new(t.x, t.y);
                if (injectedGrid.IsPointWalkable(fromPlan))
                {
                    if (!injectedGrid.CanTraverseSegment(fromPlan, toPlan))
                    {
                        return false;
                    }
                }
                else if (!allowOffGridStart)
                {
                    return false;
                }
                else if (injectedGrid.IsPointWalkable(toPlan))
                {
                    if (!injectedGrid.HasUnobstructedSupportSegment(fromPlan, toPlan))
                    {
                        return false;
                    }
                }
                else if (hasJoinTarget)
                {
                    Vector2 jt = PlanSpace.FromUnity(joinTarget);
                    if (
                        !injectedGrid.CanStepMonotonicEscape(
                            fromPlan,
                            toPlan,
                            new Planar(jt.x, jt.y)
                        )
                    )
                    {
                        return false;
                    }
                }
                else
                {
                    return false;
                }
            }

            return canRoll(from, to);
        }

        public bool IsWalkablePosition(RobotVac robot, Vector3 position)
        {
            if (injectedGrid == null)
            {
                return true;
            }

            Vector2 plan = PlanSpace.FromUnity(position);
            return injectedGrid.IsPointWalkable(new Planar(plan.x, plan.y));
        }

        public bool IsDockActive(RobotVac robot) => DockActive;

        public bool CanTraverseLookahead(RobotVac robot, Vector3 from, Vector3 to, bool dockLane)
        {
            if (dockLane || injectedGrid == null)
            {
                return false;
            }

            Vector2 f = PlanSpace.FromUnity(from);
            Vector2 t = PlanSpace.FromUnity(to);
            return injectedGrid.CanTraverseSegment(new Planar(f.x, f.y), new Planar(t.x, t.y));
        }

        public bool InDockLane(RobotVac robot, Vector3 position) =>
            !realDockLaneCheck || RobotReturn.InDockLane(robot, position);

        public bool HasCleanableDirtUnderBrush(RobotVac robot, float minDirt) => false;

        public bool TryGetInjectedFloorGrid(
            RobotVac robot,
            out RobotFloorGrid? grid,
            out bool buildPending
        )
        {
            if (BuildPending)
            {
                grid = null;
                buildPending = true;
                return true;
            }

            grid = injectedGrid;
            buildPending = false;
            return injectedGrid != null;
        }

        public bool IsValidSavedPose(RobotVac robot, Vector3 savedPos)
        {
            float floorY = PlanSpace.FloorY(robot.Level);
            if (MathF.Abs(savedPos.y - floorY) > RobotDockGuard.MaxFlatFloorHeightError)
            {
                return false;
            }

            if (injectedGrid == null)
            {
                return true;
            }

            Vector2 plan = PlanSpace.FromUnity(savedPos);
            return injectedGrid.IsPointWalkable(new Planar(plan.x, plan.y));
        }

        public bool TryRecoverInvalidPose(
            RobotVac robot,
            Vector3 invalidPos,
            out Vector3 repairedPos
        ) => RobotFloorMap.TryRecoverInvalidPose(robot, invalidPos, out repairedPos);
    }
}
