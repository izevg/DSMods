using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static partial class RobotFloorMap
{
    private const float BrushRadius = 0.165f;

    private static readonly RobotRouteSearchBuffer SearchBuffer = new();

    private static readonly List<Planar> ScratchWaypoints = new(64);

    internal static bool IsPointWalkable(RobotVac robot, Vector3 worldPos)
    {
        if (!TryGetGrid(robot, out RobotFloorGrid? grid) || grid == null)
        {
            return false;
        }

        Vector2 plan = PlanSpace.FromUnity(worldPos);
        return grid.IsPointWalkable(new Planar(plan.x, plan.y));
    }

    internal static bool TryPickNearestDirt(RobotVac robot, RobotRuntime state, float minDirt)
    {
        state.CurrentMinDirt = minDirt;
        CleanSystem? clean = robot.sys;
        DirtGrid? dirtGrid = clean != null ? clean.Grid(robot.Level) : null;
        if (dirtGrid == null)
        {
            state.DeferringForFloorBuild = false;
            state.TargetBlockId = -1;
            return false;
        }

        if (
            !TryAcquireReadyGridForPick(robot, state, dirtGrid, minDirt, out RobotFloorGrid? grid)
            || grid == null
        )
        {
            return false;
        }

        state.SyncTopologyRevision(grid.Revision, robot.skip, grid);
        Planar startPlan = GetSearchStartPlan(robot);
        if (
            !TrySearchNearestDirt(
                robot,
                state,
                grid,
                dirtGrid,
                startPlan,
                minDirt,
                out DirtTargetResult target
            )
        )
        {
            state.TargetBlockId = -1;
            return false;
        }

        float floorY = PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset;
        robot.target = PlanSpace.ToUnity(target.StandPoint.X, target.StandPoint.Y, floorY);
        state.TargetBlockId = target.BlockId;
        state.MidRouteDetourAttempted = false;
        state.WipeDwellSeconds = 0f;

        if (robot.mode != RobotVac.Mode.Docked)
        {
            ApplyPlannedCorners(robot, state, grid, startPlan, floorY, ScratchWaypoints);
        }

        return true;
    }

    private static bool TryAcquireReadyGridForPick(
        RobotVac robot,
        RobotRuntime state,
        DirtGrid dirtGrid,
        float minDirt,
        out RobotFloorGrid? grid
    )
    {
        if (
            TryGetGrid(
                robot,
                out grid,
                out bool buildPending,
                allowSync: false,
                refreshDynamic: true
            )
            && grid != null
        )
        {
            state.DeferringForFloorBuild = false;
            state.DeferredPickJustOccurredInTick = false;
            return true;
        }

        if (buildPending)
        {
            bool wasDeferring = state.DeferringForFloorBuild;
            state.DeferringForFloorBuild = true;
            state.DeferredPickMinDirt = wasDeferring
                ? MathF.Min(state.DeferredPickMinDirt, minDirt)
                : minDirt;
            if (RobotVacLifetime.IsInsideTick(robot))
            {
                state.DeferredPickJustOccurredInTick = true;
            }

            if (
                RobotVacLifetime.IsInsideManualToggle(robot)
                && robot.mode == RobotVac.Mode.Docked
                && dirtGrid.MaxBlock >= minDirt
            )
            {
                state.ManualStartPending = true;
                state.ManualStartQueuedThisToggle = true;
            }
            else if (robot.mode == RobotVac.Mode.Docked && !state.ManualStartPending)
            {
                robot.lookT = 0f;
            }
        }
        else
        {
            state.DeferringForFloorBuild = false;
            state.DeferredPickJustOccurredInTick = false;
            state.TargetBlockId = -1;
        }

        return false;
    }

    private static Planar GetSearchStartPlan(RobotVac robot)
    {
        Vector3 startWorld =
            robot.mode == RobotVac.Mode.Docked
                ? RobotWorld.Current.GetExitPoint(robot)
                : RobotWorld.Current.GetPosition(robot);
        Vector2 startPlanUnity = PlanSpace.FromUnity(startWorld);
        return new Planar(startPlanUnity.x, startPlanUnity.y);
    }

    private static bool TrySearchNearestDirt(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        DirtGrid dirtGrid,
        Planar startPlan,
        float minDirt,
        out DirtTargetResult target
    )
    {
        float now = RobotWorld.Current.TimeSeconds;
        var snapshot = new DirtGridSnapshot(
            dirtGrid.dirt,
            dirtGrid.floor,
            dirtGrid.BlocksW,
            dirtGrid.BlocksH
        );
        var request = new DirtSearchRequest(
            startPlan,
            minDirt,
            blockId => IsBlockSkipped(robot, state, blockId, now),
            startSnapRadius: robot.mode == RobotVac.Mode.Docked ? 0.45f : 0.65f,
            brushRadius: BrushRadius
        );

        ScratchWaypoints.Clear();
        return RobotRoutePlanner.TryFindNearestDirt(
            grid,
            SearchBuffer,
            snapshot,
            in request,
            ScratchWaypoints,
            out target
        );
    }

    internal static bool TryRerouteCleaningDetour(
        RobotVac robot,
        RobotRuntime state,
        Vector3 currentPos,
        Vector3 blockedGoal,
        bool allowTransientMark
    )
    {
        if (
            !TryGetGrid(
                robot,
                out RobotFloorGrid? grid,
                out bool buildPending,
                allowSync: false,
                refreshDynamic: true
            )
            || buildPending
            || grid == null
        )
        {
            return false;
        }

        if (!PrepareDetourGrid(robot, state, grid, currentPos, blockedGoal, allowTransientMark))
        {
            return false;
        }

        Vector2 startU = PlanSpace.FromUnity(currentPos);
        var startPlan = new Planar(startU.x, startU.y);
        float floorY = PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset;
        if (!TryComputeBlockDetour(robot, state, grid, startPlan, floorY, out Vector3 nextTarget))
        {
            return false;
        }

        if (!CanRollFirstDetourStep(robot, grid, currentPos, startPlan, floorY))
        {
            return false;
        }

        robot.target = nextTarget;
        ApplyPlannedCorners(robot, state, grid, startPlan, floorY, ScratchWaypoints);
        return true;
    }

    private static bool PrepareDetourGrid(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        Vector3 currentPos,
        Vector3 blockedGoal,
        bool allowTransientMark
    )
    {
        bool topologyChanged = state.HasTopologyRevisionChanged(grid.Revision, grid);
        if (!topologyChanged && !allowTransientMark)
        {
            return false;
        }

        if (topologyChanged)
        {
            state.SyncTopologyRevision(grid.Revision, robot.skip, grid);
            return true;
        }

        Vector3 toward = blockedGoal - currentPos;
        toward.y = 0f;
        if (toward.sqrMagnitude > 0.0004f)
        {
            Vector3 blockedAhead = currentPos + toward.normalized * 0.14f;
            Vector2 blockedPlan = PlanSpace.FromUnity(blockedAhead);
            if (grid.TryCellOf(blockedPlan.x, blockedPlan.y, out int bcx, out int bcy))
            {
                grid.MarkWalkableBlocked(bcx, bcy);
            }
        }

        state.MidRouteDetourAttempted = true;
        return true;
    }

    private static bool TryComputeBlockDetour(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        Planar startPlan,
        float floorY,
        out Vector3 nextTargetWorld
    )
    {
        nextTargetWorld = robot.target;
        CleanSystem? clean = robot.sys;
        DirtGrid? dirtGrid = clean != null ? clean.Grid(robot.Level) : null;
        if (dirtGrid == null || state.TargetBlockId < 0)
        {
            return false;
        }

        ScratchWaypoints.Clear();
        var snapshot = new DirtGridSnapshot(
            dirtGrid.dirt,
            dirtGrid.floor,
            dirtGrid.BlocksW,
            dirtGrid.BlocksH
        );
        if (
            !RobotRoutePlanner.TryFindDetourToBlock(
                grid,
                SearchBuffer,
                snapshot,
                state.TargetBlockId,
                startPlan,
                ScratchWaypoints,
                out DirtTargetResult detour,
                startSnapRadius: 0.65f,
                brushRadius: BrushRadius
            )
            || ScratchWaypoints.Count == 0
        )
        {
            return false;
        }

        nextTargetWorld = PlanSpace.ToUnity(detour.StandPoint.X, detour.StandPoint.Y, floorY);
        return true;
    }

    private static bool CanRollFirstDetourStep(
        RobotVac robot,
        RobotFloorGrid grid,
        Vector3 currentPos,
        Planar startPlan,
        float floorY
    )
    {
        Vector3 firstCorner = PlanSpace.ToUnity(
            ScratchWaypoints[0].X,
            ScratchWaypoints[0].Y,
            floorY
        );
        bool joining = !grid.IsPointWalkable(startPlan);
        Vector3 probeStep = firstCorner;
        Vector3 toFirst = firstCorner - currentPos;
        toFirst.y = 0f;
        if (toFirst.magnitude > 0.08f)
        {
            probeStep = currentPos + toFirst.normalized * 0.08f;
            probeStep.y = currentPos.y;
        }

        return RobotWorld.Current.CanRoll(
            robot,
            currentPos,
            probeStep,
            dockLane: false,
            allowOffGridStart: joining,
            hasJoinTarget: joining,
            joinTarget: firstCorner
        );
    }

    internal static bool TryPlanPath(
        RobotVac robot,
        RobotRuntime state,
        Vector3 fromWorld,
        Vector3 toWorld,
        float startSnapRadius = 0.65f,
        float goalSnapRadius = 0.20f
    ) => TryPlanPath(robot, state, fromWorld, toWorld, out _, startSnapRadius, goalSnapRadius);

    internal static bool TryPlanPath(
        RobotVac robot,
        RobotRuntime state,
        Vector3 fromWorld,
        Vector3 toWorld,
        out bool buildPending,
        float startSnapRadius = 0.65f,
        float goalSnapRadius = 0.20f
    )
    {
        if (
            !TryGetGrid(
                robot,
                out RobotFloorGrid? grid,
                out buildPending,
                allowSync: false,
                refreshDynamic: true
            )
            || grid == null
        )
        {
            return false;
        }

        Vector2 fromU = PlanSpace.FromUnity(fromWorld);
        Vector2 toU = PlanSpace.FromUnity(toWorld);
        var fromPlan = new Planar(fromU.x, fromU.y);
        var toPlan = new Planar(toU.x, toU.y);

        ScratchWaypoints.Clear();
        if (
            !RobotRoutePlanner.TryFindPath(
                grid,
                SearchBuffer,
                fromPlan,
                toPlan,
                ScratchWaypoints,
                out _,
                startSnapRadius,
                goalSnapRadius
            )
        )
        {
            return false;
        }

        float floorY = PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset;
        ApplyPlannedCorners(robot, state, grid, fromPlan, floorY, ScratchWaypoints);
        return true;
    }

    internal static bool TryRecoverInvalidPose(
        RobotVac robot,
        Vector3 invalidWorld,
        out Vector3 repairedWorld
    )
    {
        repairedWorld = invalidWorld;
        if (
            !TryGetGrid(
                robot,
                out RobotFloorGrid? grid,
                out _,
                allowSync: true,
                refreshDynamic: true
            )
            || grid == null
        )
        {
            return false;
        }

        Vector2 invalidU = PlanSpace.FromUnity(invalidWorld);
        Vector2 exitU = PlanSpace.FromUnity(RobotWorld.Current.GetExitPoint(robot));
        if (
            !RobotRoutePlanner.TryFindNearestConnectedWalkable(
                grid,
                SearchBuffer,
                new Planar(invalidU.x, invalidU.y),
                new Planar(exitU.x, exitU.y),
                out Planar safePlan
            )
        )
        {
            return false;
        }

        float floorY = PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset;
        repairedWorld = PlanSpace.ToUnity(safePlan.X, safePlan.Y, floorY);
        return true;
    }

    internal static bool CanTraverseLookahead(
        RobotVac robot,
        Vector3 fromWorld,
        Vector3 toWorld,
        bool dockLane
    )
    {
        if (dockLane)
        {
            return false;
        }

        if (!TryGetGrid(robot, out RobotFloorGrid? grid) || grid == null)
        {
            return false;
        }

        Vector2 fromU = PlanSpace.FromUnity(fromWorld);
        Vector2 toU = PlanSpace.FromUnity(toWorld);
        return grid.CanTraverseSegment(new Planar(fromU.x, fromU.y), new Planar(toU.x, toU.y));
    }

    internal static bool HasCleanableDirtUnderBrush(RobotVac robot, float minDirt)
    {
        CleanSystem? clean = robot.sys;
        DirtGrid? dirtGrid = clean != null ? clean.Grid(robot.Level) : null;
        if (dirtGrid == null)
        {
            return false;
        }

        Vector2 pos = PlanSpace.FromUnity(RobotWorld.Current.GetPosition(robot));
        int minCx = Math.Max(
            0,
            (int)MathF.Floor((pos.x - BrushRadius - dirtGrid.x0) / DirtGrid.Cell)
        );
        int maxCx = Math.Min(
            dirtGrid.w - 1,
            (int)MathF.Floor((pos.x + BrushRadius - dirtGrid.x0) / DirtGrid.Cell)
        );
        int minCy = Math.Max(
            0,
            (int)MathF.Floor((pos.y - BrushRadius - dirtGrid.y0) / DirtGrid.Cell)
        );
        int maxCy = Math.Min(
            dirtGrid.h - 1,
            (int)MathF.Floor((pos.y + BrushRadius - dirtGrid.y0) / DirtGrid.Cell)
        );

        float radiusSq = BrushRadius * BrushRadius;
        float cellThreshold = MathF.Max(0.02f, minDirt * 0.5f);
        for (int cy = minCy; cy <= maxCy; cy++)
        {
            float dy = dirtGrid.CentreY(cy) - pos.y;
            float dySq = dy * dy;
            if (dySq > radiusSq)
            {
                continue;
            }

            int row = cy * dirtGrid.w;
            for (int cx = minCx; cx <= maxCx; cx++)
            {
                int idx = row + cx;
                if (!dirtGrid.floor[idx] || dirtGrid.dirt[idx] < cellThreshold)
                {
                    continue;
                }

                float dx = dirtGrid.CentreX(cx) - pos.x;
                if (dx * dx + dySq <= radiusSq)
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static int GetRevision(RobotVac robot) =>
        TryGetGrid(robot, out RobotFloorGrid? grid) && grid != null ? grid.Revision : 0;

    internal static void MarkBlockedAhead(RobotVac robot, Vector3 blockedWorldPoint)
    {
        if (!TryGetGrid(robot, out RobotFloorGrid? grid) || grid == null)
        {
            return;
        }

        Vector2 plan = PlanSpace.FromUnity(blockedWorldPoint);
        if (grid.TryCellOf(plan.x, plan.y, out int cx, out int cy))
        {
            grid.MarkWalkableBlocked(cx, cy);
        }
    }

    private static bool IsBlockSkipped(RobotVac robot, RobotRuntime state, int blockId, float now)
    {
        if (state.IsBlockFailed(blockId))
        {
            return true;
        }

        return robot.skip != null
            && robot.skip.TryGetValue(blockId, out float expiry)
            && expiry > now;
    }

    private static void ApplyPlannedCorners(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        Planar startPlan,
        float floorY,
        List<Planar> waypoints
    )
    {
        robot.corners.Clear();
        for (int i = 0; i < waypoints.Count; i++)
        {
            Planar wp = waypoints[i];
            robot.corners.Add(PlanSpace.ToUnity(wp.X, wp.Y, floorY));
        }

        robot.corner = 0;
        robot.waitT = 0f;
        robot.stuckT = 0f;
        robot.stuckFrom = RobotWorld.Current.GetPosition(robot);
        state.JoiningFloorGrid = !grid.IsPointWalkable(startPlan);
        state.Progress.Reset();
    }
}
