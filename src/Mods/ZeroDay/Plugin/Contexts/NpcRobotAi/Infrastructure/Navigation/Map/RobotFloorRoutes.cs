using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.Domain.Scheduling;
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

    internal static bool IsPointWalkable(RobotVac robot, Vector3 worldPos)
    {
        if (!TryGetGrid(robot, out RobotFloorGrid? grid) || grid == null)
        {
            return false;
        }

        Vector2 plan = PlanSpace.FromUnity(worldPos);
        return grid.IsPointWalkable(new Planar(plan.x, plan.y));
    }

    internal static bool TryPickNearestDirt(
        RobotVac robot,
        RobotRuntime state,
        float minDirt,
        bool fromRobotPick = false
    )
    {
        state.CurrentMinDirt = minDirt;
        CleanSystem? clean = robot.sys;
        DirtGrid? dirt = clean != null ? clean.Grid(robot.Level) : null;
        if (dirt == null)
        {
            state.CancelRoute();
            state.TargetBlockId = -1;
            return false;
        }

        if (
            !TryAcquireReadyGridForPick(
                robot,
                state,
                dirt,
                minDirt,
                fromRobotPick,
                out RobotFloorGrid? grid
            ) || grid is null
        )
        {
            return false;
        }

        state.DeferringForFloorBuild = false;
        state.DeferredPickJustOccurred = false;
        state.SyncTopologyRevision(grid.Revision, robot.skip, grid);
        Planar start = GetSearchStartPlan(robot);
        RouteStatus status = SearchDirt(
            robot,
            state,
            grid,
            dirt,
            start,
            minDirt,
            onlyBlock: -1,
            out DirtTargetResult target,
            out IReadOnlyList<Planar> waypoints
        );
        if (status == RouteStatus.Found)
        {
            PublishDirtRoute(robot, state, grid, start, target, waypoints, isDetour: false);
            state.CancelRoute();
            return true;
        }

        if (status == RouteStatus.Pending)
        {
            DeferPick(robot, state, dirt, minDirt, building: false, fromRobotPick);
        }
        else
        {
            state.CancelRoute();
            state.TargetBlockId = -1;
        }

        return false;
    }

    private static bool TryAcquireReadyGridForPick(
        RobotVac robot,
        RobotRuntime state,
        DirtGrid dirt,
        float minDirt,
        bool fromRobotPick,
        out RobotFloorGrid? grid
    )
    {
        if (!TryGetGrid(robot, out grid, out bool building, refreshDynamic: true) || grid == null)
        {
            state.CancelRoute();
            state.DeferringForFloorBuild = building;
            if (building)
            {
                DeferPick(robot, state, dirt, minDirt, building: true, fromRobotPick);
            }
            else
            {
                state.TargetBlockId = -1;
            }

            return false;
        }

        if (
            state.DetourPending
            || (state.HasPendingRoute && state.RouteKind != RobotRouteKind.Cleaning)
        )
        {
            state.CancelRoute();
        }

        return true;
    }

    private static void DeferPick(
        RobotVac robot,
        RobotRuntime state,
        DirtGrid dirt,
        float min,
        bool building,
        bool fromRobotPick
    )
    {
        state.DeferredPickMinDirt = min;
        state.DeferringForDirtRoute = !building;
        if (
            RobotVacLifetime.IsInsideTick(robot)
            || (
                fromRobotPick
                && robot.mode == RobotVac.Mode.Cleaning
                && !RobotVacLifetime.IsInsideManualToggle(robot)
            )
        )
        {
            state.DeferredPickJustOccurred = true;
        }

        if (
            RobotVacLifetime.IsInsideManualToggle(robot)
            && robot.mode == RobotVac.Mode.Docked
            && dirt.MaxBlock >= min
        )
        {
            state.ManualStartPending = true;
            state.ManualStartQueuedThisToggle = true;
        }
        else if (building && robot.mode == RobotVac.Mode.Docked && !state.ManualStartPending)
        {
            robot.lookT = 0f;
        }
    }

    private static void PublishDirtRoute(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        Planar start,
        DirtTargetResult target,
        IReadOnlyList<Planar> waypoints,
        bool isDetour
    )
    {
        float floorY = PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset;
        robot.target = PlanSpace.ToUnity(target.StandPoint.X, target.StandPoint.Y, floorY);
        state.TargetBlockId = target.BlockId;
        if (!NpcRobotAiModule.CooperativeDirtRouting || state.BrushApproach.Select(target))
        {
            if (!isDetour)
            {
                state.MidRouteDetourAttempted = false;
            }

            state.WipeDwellSeconds = 0f;
        }

        if (robot.mode != RobotVac.Mode.Docked)
        {
            ApplyPlannedCorners(robot, state, grid, start, floorY, waypoints);
        }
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

    private enum LocalDirtOutcome
    {
        NotApplicable,
        Found,
        Missed,
        Deferred,
    }

    private static RouteStatus SearchDirt(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        DirtGrid source,
        Planar start,
        float min,
        int onlyBlock,
        out DirtTargetResult target,
        out IReadOnlyList<Planar> waypoints
    )
    {
        if (!NpcRobotAiModule.CooperativeDirtRouting)
        {
            return SearchDirtReference(
                robot,
                state,
                grid,
                source,
                start,
                min,
                onlyBlock,
                out target,
                out waypoints
            );
        }

        LocalDirtOutcome local = TrySearchLocalDirt(
            robot,
            state,
            grid,
            source,
            start,
            min,
            onlyBlock,
            out target,
            out waypoints,
            out long? localStartTicks
        );
        if (local == LocalDirtOutcome.Found)
        {
            return RouteStatus.Found;
        }

        if (local == LocalDirtOutcome.Deferred)
        {
            return RouteStatus.Pending;
        }

        RouteStatus status = SearchIndexedDirt(
            robot,
            state,
            grid,
            source,
            start,
            min,
            onlyBlock,
            localStartTicks
        );
        if (status == RouteStatus.Found)
        {
            target = state.Route!.Target;
            waypoints = state.Route.Waypoints;
        }
        else
        {
            target = default;
            waypoints = Array.Empty<Planar>();
        }

        return status;
    }

    private static LocalDirtOutcome TrySearchLocalDirt(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        DirtGrid source,
        Planar start,
        float min,
        int onlyBlock,
        out DirtTargetResult target,
        out IReadOnlyList<Planar> waypoints,
        out long? carriedStartTicks
    )
    {
        target = default;
        waypoints = Array.Empty<Planar>();
        carriedStartTicks = null;
        LocalDirtOutcome admission = TryAdmitLocalDirt(
            robot,
            state,
            grid,
            onlyBlock,
            out CooperativeFrameBudget? budget
        );
        if (admission != LocalDirtOutcome.Found || budget is null)
        {
            return admission;
        }

        IRobotWorld world = RobotWorld.Current;
        long startTicks = world.GetTimestamp();
        RobotDirtIndex.Snapshot? snapshot = TryAcquireDirtSnapshot(
            budget,
            state,
            source,
            world.FrameCount,
            RobotRouteKind.Cleaning
        );
        float now = world.TimeSeconds;
        if (IsWaitingForCooldown(state, snapshot, now))
        {
            RecordElapsedSince(budget, world, startTicks);
            return LocalDirtOutcome.Deferred;
        }

        var filter = new LocalDirtStandFilter(robot, state, source, now);
        bool found = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            state.RouteBuffer,
            snapshot!,
            start,
            min,
            0.65f,
            BrushRadius,
            ref filter,
            state.ReferenceWaypoints,
            out target
        );
        if (!found)
        {
            carriedStartTicks = startTicks;
            return LocalDirtOutcome.Missed;
        }

        RecordElapsedSince(budget, world, startTicks);
        budget.TrackWork(state.BudgetParticipant, pending: false);
        state.WaitingDirt = null;
        waypoints = state.ReferenceWaypoints;
        return LocalDirtOutcome.Found;
    }

    private static bool IsWaitingForCooldown(
        RobotRuntime state,
        RobotDirtIndex.Snapshot? snapshot,
        float now
    ) =>
        snapshot is null
        || (ReferenceEquals(state.WaitingDirt, snapshot) && now < state.BrushApproach.NextAttempt);

    private static LocalDirtOutcome TryAdmitLocalDirt(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        int onlyBlock,
        out CooperativeFrameBudget? budget
    )
    {
        budget = null;
        if (
            onlyBlock >= 0
            || robot.mode != RobotVac.Mode.Cleaning
            || state.Route != null
            || robot.sys == null
        )
        {
            return LocalDirtOutcome.NotApplicable;
        }

        if (!state.BrushApproach.Matches(grid))
        {
            state.BrushApproach.Sync(grid);
            state.WaitingDirt = null;
        }

        budget = GetOrCreateOwner(robot.sys).Budget;
        int frame = RobotWorld.Current.FrameCount;
        if (!budget.CanAcquireWork(frame, state.BudgetParticipant, null))
        {
            budget.DeferWork(frame, state.BudgetParticipant);
            return LocalDirtOutcome.Deferred;
        }

        return LocalDirtOutcome.Found;
    }

    private static void RecordElapsedSince(
        CooperativeFrameBudget budget,
        IRobotWorld world,
        long startTicks
    )
    {
        double elapsedMs = (world.GetTimestamp() - startTicks) * 1000.0 / Stopwatch.Frequency;
        budget.RecordElapsed(elapsedMs);
    }

    private readonly struct LocalDirtStandFilter(
        RobotVac robot,
        RobotRuntime state,
        DirtGrid source,
        float now
    ) : IDirtStandFilter
    {
        public bool IsBlockSkipped(int blockId) =>
            RobotFloorMap.IsBlockSkipped(robot, state, blockId, now);

        public bool IsStandDeferred(int blockId, int standCellIndex) =>
            state.BrushApproach.HasCooldown
            && state.BrushApproach.IsDeferred(
                blockId,
                standCellIndex,
                now,
                RobotFloorMap.BlockDirt(source, blockId)
            );
    }

    private static RouteStatus SearchDirtReference(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        DirtGrid source,
        Planar start,
        float min,
        int onlyBlock,
        out DirtTargetResult target,
        out IReadOnlyList<Planar> waypoints
    )
    {
        state.CancelRoute();
        var dirt = new DirtGridSnapshot(source.dirt, source.floor, source.BlocksW, source.BlocksH);
        List<Planar> output = state.ReferenceWaypoints;
        float now = RobotWorld.Current.TimeSeconds;
        var search = new DirtSearchRequest(
            start,
            min,
            blockId => IsBlockSkipped(robot, state, blockId, now),
            startSnapRadius: robot.mode == RobotVac.Mode.Docked ? 0.45f : 0.65f,
            brushRadius: BrushRadius
        );
        bool found =
            onlyBlock < 0
                ? RobotRoutePlanner.TryFindNearestDirt(
                    grid,
                    state.RouteBuffer,
                    dirt,
                    in search,
                    output,
                    out target
                )
                : RobotRoutePlanner.TryFindDetourToBlock(
                    grid,
                    state.RouteBuffer,
                    dirt,
                    onlyBlock,
                    start,
                    output,
                    out target
                );
        waypoints = output;
        return found ? RouteStatus.Found : RouteStatus.NoRoute;
    }

    private static RouteStatus SearchIndexedDirt(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        DirtGrid source,
        Planar start,
        float min,
        int onlyBlock,
        long? carriedStartTicks = null
    )
    {
        if (!state.BrushApproach.Matches(grid))
        {
            state.BrushApproach.Sync(grid);
            state.WaitingDirt = null;
        }

        RobotRouteKind kind = onlyBlock < 0 ? RobotRouteKind.Cleaning : RobotRouteKind.Detour;
        IRobotWorld world = RobotWorld.Current;
        float now = world.TimeSeconds;
        CooperativeFrameBudget? budget =
            robot.sys != null ? GetOrCreateOwner(robot.sys).Budget : null;
        if (budget is null)
        {
            return RouteStatus.NoRoute;
        }

        RobotDirtIndex.Snapshot? snapshot = TryAcquireDirtSnapshot(
            budget,
            state,
            source,
            world.FrameCount,
            kind
        );
        if (
            snapshot is null
            || (
                onlyBlock < 0
                && ReferenceEquals(state.WaitingDirt, snapshot)
                && now < state.BrushApproach.NextAttempt
            )
        )
        {
            RecordCarriedIfAny(budget, world, carriedStartTicks);
            return RouteStatus.Pending;
        }

        state.WaitingDirt = null;
        PrepareDirtRoute(robot, state, grid, source, start, min, onlyBlock, kind, snapshot, now);
        RouteStatus status = RunSlice(
            budget,
            state,
            kind != RobotRouteKind.Cleaning,
            carriedStartTicks
        );
        return FinalizeIndexedDirtStatus(robot, state, snapshot, onlyBlock, now, status);
    }

    private static void RecordCarriedIfAny(
        CooperativeFrameBudget budget,
        IRobotWorld world,
        long? carriedStartTicks
    )
    {
        if (carriedStartTicks is { } startTicks)
        {
            RecordElapsedSince(budget, world, startTicks);
        }
    }

    private static RouteStatus FinalizeIndexedDirtStatus(
        RobotVac robot,
        RobotRuntime state,
        RobotDirtIndex.Snapshot snapshot,
        int onlyBlock,
        float now,
        RouteStatus status
    )
    {
        if (
            onlyBlock < 0
            && status == RouteStatus.Found
            && IsBlockSkipped(robot, state, state.Route!.Target.BlockId, now)
        )
        {
            state.CancelRoute();
            return RouteStatus.Pending;
        }

        if (onlyBlock < 0 && status == RouteStatus.NoRoute && state.BrushApproach.NextAttempt > now)
        {
            state.Route = null;
            state.WaitingDirt = snapshot;
            return RouteStatus.Pending;
        }

        return status;
    }

    private static RobotDirtIndex.Snapshot? TryAcquireDirtSnapshot(
        CooperativeFrameBudget budget,
        RobotRuntime state,
        DirtGrid source,
        int frame,
        RobotRouteKind kind
    )
    {
        if (RobotDirtSource.TryReadCached(source, frame, out RobotDirtIndex.Snapshot? snapshot))
        {
            state.DeferringForDetour = false;
            return snapshot;
        }

        if (!budget.CanAcquireWork(frame, state.BudgetParticipant, state.Route))
        {
            budget.DeferWork(frame, state.BudgetParticipant);
            if (kind == RobotRouteKind.Detour)
            {
                state.DeferringForDetour = true;
            }

            return null;
        }

        state.DeferringForDetour = false;
        return RobotDirtSource.For(source).Read(frame);
    }

    private static void PrepareDirtRoute(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        DirtGrid source,
        Planar start,
        float min,
        int onlyBlock,
        RobotRouteKind kind,
        RobotDirtIndex.Snapshot snapshot,
        float now
    )
    {
        if (
            state.Route == null
            || state.RouteKind != kind
            || state.RouteBlock != onlyBlock
            || state.RouteThreshold != min
            || state.RouteRecheckAfter <= now
            || !state.Route.Matches(grid, start)
            || !state.Route.TryUpdateDirt(snapshot)
        )
        {
            var request = new DirtSearchRequest(
                start,
                min,
                onlyBlock < 0 && (state.HasFailedBlocks || robot.skip is { Count: > 0 })
                    ? blockId => IsBlockSkipped(robot, state, blockId, now)
                    : null,
                startSnapRadius: robot.mode == RobotVac.Mode.Docked ? 0.45f : 0.65f,
                brushRadius: BrushRadius
            );
            state.Route = new RobotRoutePlanner.RouteJob(
                grid,
                state.RouteBuffer,
                snapshot,
                in request,
                (block, cell) =>
                    state.BrushApproach.HasCooldown
                    && state.BrushApproach.IsDeferred(
                        block,
                        cell,
                        RobotWorld.Current.TimeSeconds,
                        BlockDirt(source, block)
                    ),
                onlyBlock
            );
            state.RouteKind = kind;
            state.RouteBlock = onlyBlock;
            state.RouteThreshold = min;
            state.RouteRecheckAfter = EarlierExclusionEnds(robot, state, now);
        }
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
            || grid == null
        )
        {
            if (!buildPending)
            {
                state.CancelRoute();
                state.TargetBlockId = -1;
            }

            return false;
        }

        if (
            !state.DetourPending
            && !PrepareDetourGrid(robot, state, grid, currentPos, blockedGoal, allowTransientMark)
        )
        {
            return false;
        }

        return ContinueDetour(robot, state, grid, currentPos);
    }

    private static bool ContinueDetour(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        Vector3 position
    )
    {
        DirtGrid? dirt = robot.sys != null ? robot.sys.Grid(robot.Level) : null;
        int block = state.TargetBlockId;
        if (
            dirt == null
            || block < 0
            || block >= dirt.BlocksW * dirt.BlocksH
            || dirt.BlockMean(block % dirt.BlocksW, block / dirt.BlocksW, out _, out _)
                < state.CurrentMinDirt
        )
        {
            state.CancelRoute();
            state.TargetBlockId = -1;
            return false;
        }

        Vector2 startU = PlanSpace.FromUnity(position);
        var start = new Planar(startU.x, startU.y);
        RouteStatus status = SearchDirt(
            robot,
            state,
            grid,
            dirt,
            start,
            0f,
            state.TargetBlockId,
            out DirtTargetResult target,
            out IReadOnlyList<Planar> waypoints
        );
        if (status == RouteStatus.Pending)
        {
            return true;
        }

        float floorY = PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset;
        bool found =
            status == RouteStatus.Found
            && waypoints.Count > 0
            && CanRollFirstDetourStep(robot, grid, position, start, floorY, waypoints[0]);
        if (found)
        {
            PublishDirtRoute(robot, state, grid, start, target, waypoints, isDetour: true);
        }

        state.CancelRoute();
        return found;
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

    private static bool CanRollFirstDetourStep(
        RobotVac robot,
        RobotFloorGrid grid,
        Vector3 currentPos,
        Planar startPlan,
        float floorY,
        Planar waypoint
    )
    {
        Vector3 firstCorner = PlanSpace.ToUnity(waypoint.X, waypoint.Y, floorY);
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
    ) =>
        TryPlanPath(
            robot,
            state,
            fromWorld,
            toWorld,
            out _,
            startSnapRadius,
            goalSnapRadius,
            cooperative: false
        );

    internal static bool TryPlanPath(
        RobotVac robot,
        RobotRuntime state,
        Vector3 fromWorld,
        Vector3 toWorld,
        out bool buildPending,
        float startSnapRadius = 0.65f,
        float goalSnapRadius = 0.20f,
        bool cooperative = true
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
            state.CancelRoute();
            return false;
        }

        Vector2 fromU = PlanSpace.FromUnity(fromWorld);
        Vector2 toU = PlanSpace.FromUnity(toWorld);
        var fromPlan = new Planar(fromU.x, fromU.y);
        var toPlan = new Planar(toU.x, toU.y);

        if (!cooperative || !NpcRobotAiModule.CooperativeDirtRouting)
        {
            state.CancelRoute();
            List<Planar> waypoints = state.ReferenceWaypoints;
            bool found = RobotRoutePlanner.TryFindPath(
                grid,
                state.RouteBuffer,
                fromPlan,
                toPlan,
                waypoints,
                out _,
                startSnapRadius,
                goalSnapRadius
            );
            if (found)
            {
                ApplyPlannedCorners(
                    robot,
                    state,
                    grid,
                    fromPlan,
                    PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset,
                    waypoints
                );
            }

            return found;
        }

        return PlanCooperativePath(
            robot,
            state,
            grid,
            fromPlan,
            toPlan,
            startSnapRadius,
            goalSnapRadius,
            out buildPending
        );
    }

    private static bool PlanCooperativePath(
        RobotVac robot,
        RobotRuntime state,
        RobotFloorGrid grid,
        Planar start,
        Planar goal,
        float startSnapRadius,
        float goalSnapRadius,
        out bool pending
    )
    {
        state.SyncTopologyRevision(grid.Revision, robot.skip, grid);
        if (
            state.RouteKind != RobotRouteKind.Returning
            || state.Route == null
            || !state.Route.Matches(grid, start)
            || state.RouteGoal != goal
        )
        {
            state.Route = new RobotRoutePlanner.RouteJob(
                grid,
                state.RouteBuffer,
                start,
                goal,
                startSnapRadius,
                goalSnapRadius
            );
            state.RouteKind = RobotRouteKind.Returning;
            state.RouteGoal = goal;
        }

        CooperativeFrameBudget? budget =
            robot.sys != null ? GetOrCreateOwner(robot.sys).Budget : null;
        RouteStatus status = RunSlice(budget, state, priority: true);
        pending = status == RouteStatus.Pending;
        if (pending)
        {
            return false;
        }

        if (status == RouteStatus.Found)
        {
            ApplyPlannedCorners(
                robot,
                state,
                grid,
                start,
                PlanSpace.FloorY(robot.Level) + RobotDockGuard.FloorHoverOffset,
                state.Route.Waypoints
            );
        }

        state.CancelRoute();
        return status == RouteStatus.Found;
    }

    private static RouteStatus RunSlice(
        CooperativeFrameBudget? budget,
        RobotRuntime state,
        bool priority,
        long? carriedStartTicks = null
    )
    {
        IRobotWorld world = RobotWorld.Current;
        int frame = world.FrameCount;
        RobotRoutePlanner.RouteJob route = state.Route!;
        RouteStatus status = route.Step(0);
        if (budget is null)
        {
            return route.Step(int.MaxValue);
        }

        bool recorded = false;
        if (status == RouteStatus.Pending)
        {
            double granted = budget.AcquireWork(frame, state.BudgetParticipant, route, priority);
            if (granted > 0.0)
            {
                long start = carriedStartTicks ?? world.GetTimestamp();
                double elapsed;
                do
                {
                    status = route.Step(32);
                    elapsed = (world.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
                } while (status == RouteStatus.Pending && elapsed < granted);

                budget.RecordElapsed(elapsed);
                recorded = true;
            }
        }

        if (!recorded && carriedStartTicks is { } missedStart)
        {
            RecordElapsedSince(budget, world, missedStart);
        }

        budget.TrackWork(state.BudgetParticipant, status == RouteStatus.Pending);
        return status;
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
        RobotRouteSearchBuffer buffer =
            RobotVacState.TryGetState(robot, out RobotRuntime state) && !state.HasPendingRoute
                ? state.RouteBuffer
                : new RobotRouteSearchBuffer();
        if (
            !RobotRoutePlanner.TryFindNearestConnectedWalkable(
                grid,
                buffer,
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
        return dirtGrid != null
            && HasCleanableDirtAt(dirtGrid, RobotWorld.Current.GetPosition(robot), minDirt);
    }

    private static bool HasCleanableDirtAt(
        DirtGrid dirtGrid,
        Vector3 position,
        float minDirt,
        int block = -1,
        RobotFloorGrid? floor = null
    )
    {
        Vector2 pos = PlanSpace.FromUnity(position);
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
                if (
                    dx * dx + dySq <= radiusSq
                    && (block < 0 || (cy / 4) * dirtGrid.BlocksW + cx / 4 == block)
                    && (
                        floor is null
                        || (
                            floor.TryCellOf(pos.x, pos.y, out int sx, out int sy)
                            && floor.HasUnobstructedBrushLine(sx, sy, cx, cy)
                        )
                    )
                )
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static bool WantsPreciseApproach(
        RobotVac robot,
        RobotRuntime state,
        Vector3 position,
        Vector3 goal
    )
    {
        CleanSystem? clean = robot.sys;
        DirtGrid? dirt = clean != null ? clean.Grid(robot.Level) : null;
        if (
            !state.BrushApproach.HasTarget
            || dirt == null
            || state.TargetBlockId < 0
            || !TryGetGrid(robot, out RobotFloorGrid? grid)
            || grid == null
            || !state.BrushApproach.Matches(grid)
        )
        {
            return false;
        }

        state.BrushApproach.ObserveWipe(BlockDirt(dirt, state.TargetBlockId));
        bool hasDirtAtCenter = HasCleanableDirtAt(
            dirt,
            goal,
            state.CurrentMinDirt,
            state.TargetBlockId,
            grid
        );
        return hasDirtAtCenter
            && (
                state.BrushApproach.Refining
                || !HasCleanableDirtAt(
                    dirt,
                    position,
                    state.CurrentMinDirt,
                    state.TargetBlockId,
                    grid
                )
            );
    }

    private static float BlockDirt(DirtGrid grid, int block)
    {
        int x0 = block % grid.BlocksW * 4;
        int y0 = block / grid.BlocksW * 4;
        float total = 0;
        for (int y = y0; y < Math.Min(grid.h, y0 + 4); y++)
        {
            for (int x = x0; x < Math.Min(grid.w, x0 + 4); x++)
            {
                int cell = y * grid.w + x;
                if (grid.floor[cell])
                {
                    total += grid.dirt[cell];
                }
            }
        }

        return total;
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

    private static float EarlierExclusionEnds(RobotVac robot, RobotRuntime state, float now)
    {
        float deadline = state.BrushApproach.NextAttempt;
        float earliest = deadline > now ? deadline : float.PositiveInfinity;
        if (robot.skip != null)
        {
            foreach (float expiry in robot.skip.Values)
            {
                if (expiry > now)
                {
                    earliest = MathF.Min(earliest, expiry);
                }
            }
        }

        return earliest;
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
        IReadOnlyList<Planar> waypoints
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
