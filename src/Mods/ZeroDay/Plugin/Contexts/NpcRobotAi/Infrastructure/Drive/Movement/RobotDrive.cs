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
    private const float MaxSubstepSeconds = 0.05f;

    private const int MaxSubsteps = 20;

    private const float LookaheadDistance = 0.16f;

    private const float IntermediateCornerAdvance = 0.08f;

    private const float MaxWipeDwellSeconds = 1.25f;

    private static bool IsDeferred(RobotRuntime state) =>
        state.ReturnPath.Pending
        || state.DeferringForFloorBuild
        || state.DeferringForDirtRoute
        || state.DetourPending;

    private static bool IsPendingNavigation(RobotRuntime state) =>
        IsDeferred(state) || state.HasPendingRoute;

    internal static bool Advance(RobotVac robot, RobotRuntime state, float dt, bool reverse)
    {
        if (dt <= 0f || !RobotFloorMap.StepPendingBuild(robot) || IsDeferred(state))
        {
            return false;
        }

        // A standalone Drive can encounter a job without its usual tick continuation.
        if (state.HasPendingRoute)
        {
            RobotVacLifetime.ResumeNavigation(robot, state);
            return false;
        }

        if (robot.corner >= robot.corners.Count)
        {
            return HandleExhaustedCorners(robot, state);
        }

        RobotVac.Mode initialMode = robot.mode;
        int steps = Math.Min(MaxSubsteps, Math.Max(1, (int)MathF.Ceiling(dt / MaxSubstepSeconds)));
        float stepDt = dt / steps;
        for (int i = 0; i < steps; i++)
        {
            if (
                IsPendingNavigation(state)
                || RobotFloorMap.IsFloorBuildPending(robot)
                || robot.mode != initialMode
            )
            {
                return false;
            }

            if (AdvanceStep(robot, state, stepDt, reverse))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HandleExhaustedCorners(RobotVac robot, RobotRuntime state)
    {
        if (
            robot.mode is RobotVac.Mode.Returning or RobotVac.Mode.Docking
            && (
                robot.corners.Count == 0
                || !RobotWorld.Current.InDockLane(robot, RobotWorld.Current.GetPosition(robot))
            )
        )
        {
            RobotReturn.Repath(robot, state);
            return false;
        }

        return true;
    }

    private static bool AdvanceStep(RobotVac robot, RobotRuntime state, float dt, bool reverse)
    {
        if (IsPendingNavigation(state) || RobotFloorMap.IsFloorBuildPending(robot))
        {
            return false;
        }

        if (robot.corner >= robot.corners.Count)
        {
            return HandleExhaustedCorners(robot, state);
        }

        Vector3 from = RobotWorld.Current.GetPosition(robot);
        AdvanceReachedIntermediateCorners(robot, state, from, reverse);

        Vector3 goal = robot.corners[robot.corner];
        Vector3 towardGoal = goal - from;
        towardGoal.y = 0f;
        float distanceToGoal = towardGoal.magnitude;
        bool lastCorner = robot.corner == robot.corners.Count - 1;
        bool precise = IsPreciseApproach(
            robot,
            state,
            from,
            goal,
            distanceToGoal,
            reverse,
            lastCorner
        );
        state.BrushApproach.Refining = precise;
        float reach = precise ? 0.005f : (lastCorner ? RobotAvoidance.FinalCornerReach : 0.02f);

        if (distanceToGoal < reach)
        {
            return FinishCorner(robot, state, from, goal, dt, reverse, lastCorner);
        }

        bool dockLane =
            (reverse || robot.mode == RobotVac.Mode.Leaving)
            && RobotWorld.Current.InDockLane(robot, from);

        Vector3 steerTarget = ComputeSteerTarget(robot, from, goal, reverse, dockLane, lastCorner);
        Vector3 direction = ResolveSteerDirection(
            from,
            steerTarget,
            towardGoal,
            distanceToGoal,
            out float steerDistance
        );
        float speed = Turn(robot, direction, reverse, dt);
        float maxMove = lastCorner ? MathF.Min(distanceToGoal, speed * dt) : speed * dt;
        Vector3 step = from + direction * MathF.Min(steerDistance, maxMove);
        bool blocked = TryExecuteStep(robot, state, from, step, dockLane, speed, dt);
        if (precise && state.BrushApproach.RecordStep(blocked, RobotWorld.Current.TimeSeconds))
        {
            robot.corner++;
            state.Progress.Reset();
            return true;
        }

        return CheckProgress(robot, state, goal, dt, blocked);
    }

    private static bool IsPreciseApproach(
        RobotVac robot,
        RobotRuntime state,
        Vector3 from,
        Vector3 goal,
        float distanceToGoal,
        bool reverse,
        bool lastCorner
    ) =>
        lastCorner
        && !reverse
        && robot.mode == RobotVac.Mode.Cleaning
        && distanceToGoal < RobotAvoidance.FinalCornerReach
        && RobotFloorMap.WantsPreciseApproach(robot, state, from, goal);

    private static Vector3 ResolveSteerDirection(
        Vector3 from,
        Vector3 steerTarget,
        Vector3 towardGoal,
        float distanceToGoal,
        out float steerDistance
    )
    {
        Vector3 towardSteer = steerTarget - from;
        towardSteer.y = 0f;
        steerDistance = towardSteer.magnitude;
        if (steerDistance < 0.0001f)
        {
            towardSteer = towardGoal;
            steerDistance = distanceToGoal;
        }

        return towardSteer / steerDistance;
    }

    private static void AdvanceReachedIntermediateCorners(
        RobotVac robot,
        RobotRuntime state,
        Vector3 from,
        bool reverse
    )
    {
        if (reverse)
        {
            return;
        }

        while (robot.corner < robot.corners.Count - 1)
        {
            Vector3 currentGoal = robot.corners[robot.corner];
            Vector3 toCurrent = currentGoal - from;
            toCurrent.y = 0f;
            float dist = toCurrent.magnitude;
            if (dist < 0.02f)
            {
                robot.corner++;
                state.JoiningFloorGrid = false;
                state.Progress.Reset();
                continue;
            }

            if (
                dist < IntermediateCornerAdvance
                && RobotWorld.Current.CanTraverseLookahead(
                    robot,
                    from,
                    robot.corners[robot.corner + 1],
                    dockLane: false
                )
            )
            {
                robot.corner++;
                state.JoiningFloorGrid = false;
                state.Progress.Reset();
                continue;
            }

            break;
        }
    }

    private static Vector3 ComputeSteerTarget(
        RobotVac robot,
        Vector3 from,
        Vector3 currentGoal,
        bool reverse,
        bool dockLane,
        bool lastCorner
    )
    {
        if (reverse || dockLane || lastCorner)
        {
            return currentGoal;
        }

        Vector3 toCorner = currentGoal - from;
        toCorner.y = 0f;
        float remainingToCorner = toCorner.magnitude;
        if (remainingToCorner >= LookaheadDistance)
        {
            return currentGoal;
        }

        Vector3 nextCorner = robot.corners[robot.corner + 1];
        Vector3 seg = nextCorner - currentGoal;
        seg.y = 0f;
        float segLen = seg.magnitude;
        if (segLen < 0.001f)
        {
            return currentGoal;
        }

        float alongNext = MathF.Min(segLen, LookaheadDistance - remainingToCorner);
        Vector3 candidate = currentGoal + seg * (alongNext / segLen);
        return RobotWorld.Current.CanTraverseLookahead(robot, from, candidate, dockLane: false)
            ? candidate
            : currentGoal;
    }

    private static bool FinishCorner(
        RobotVac robot,
        RobotRuntime state,
        Vector3 position,
        Vector3 goal,
        float dt,
        bool reverse,
        bool lastCorner
    )
    {
        if (
            reverse
            && !RobotWorld.Current.CanRoll(
                robot,
                position,
                goal,
                dockLane: RobotWorld.Current.InDockLane(robot, position)
            )
        )
        {
            return CheckProgress(robot, state, goal, dt, blocked: true);
        }

        if (lastCorner && state.RetreatingToSafePose)
        {
            state.RetreatingToSafePose = false;
            state.JoiningFloorGrid = false;
            state.Progress.Reset();
            RobotReturn.Repath(robot, state);
            return false;
        }

        if (
            lastCorner
            && robot.mode == RobotVac.Mode.Returning
            && !RobotWorld.Current.InDockLane(robot, position)
        )
        {
            return CheckProgress(robot, state, goal, dt, blocked: true);
        }

        if (
            lastCorner
            && robot.mode == RobotVac.Mode.Cleaning
            && state.WipeDwellSeconds < MaxWipeDwellSeconds
            && (
                state.BrushApproach.HasTarget
                    ? RobotFloorMap.HasCleanableDirtUnderBrush(robot, state.CurrentMinDirt)
                    : RobotWorld.Current.HasCleanableDirtUnderBrush(robot, state.CurrentMinDirt)
            )
        )
        {
            state.WipeDwellSeconds += dt;
            robot.waitT = 0f;
            return false;
        }

        state.JoiningFloorGrid = false;
        state.BrushApproach.Refining = false;
        if (!state.BrushApproach.HasTarget)
        {
            state.WipeDwellSeconds = 0f;
        }

        state.Progress.Reset();
        robot.corner++;
        return lastCorner;
    }

    private static bool CheckProgress(
        RobotVac robot,
        RobotRuntime state,
        Vector3 goal,
        float dt,
        bool blocked
    )
    {
        Vector3 pos = RobotWorld.Current.GetPosition(robot);
        state.Progress.Observe(
            new Planar(pos.x, pos.z),
            new Planar(goal.x, goal.z),
            robot.corner,
            dt,
            blocked
        );
        robot.stuckT = state.Progress.StalledSeconds;

        if (blocked && robot.mode == RobotVac.Mode.Cleaning && state.TargetBlockId >= 0)
        {
            bool rerouted = RobotFloorMap.TryRerouteCleaningDetour(
                robot,
                state,
                pos,
                goal,
                allowTransientMark: !state.MidRouteDetourAttempted
                    && state.Progress.BlockedSeconds >= 0.20f
            );
            if (rerouted || state.TargetBlockId < 0)
            {
                // A mopped block needs a fresh pick, not a skip at the old stand.
                return !rerouted;
            }
        }

        if (robot.mode == RobotVac.Mode.Cleaning && state.Progress.IsCleaningBlocked)
        {
            robot.waitT = 0f;
            robot.blockedSkips++;
            state.Progress.Reset();
            RecordCleaningSkip(robot, state, blockedSkip: true);
            return true;
        }

        if (!state.Progress.IsStalled)
        {
            return false;
        }

        state.Progress.Reset();
        if (robot.mode == RobotVac.Mode.Cleaning)
        {
            RecordCleaningSkip(robot, state, blockedSkip: false);
            return true;
        }

        RobotReturn.HandleObstruction(robot, state, pos, goal);
        return false;
    }

    private static void RecordCleaningSkip(RobotVac robot, RobotRuntime state, bool blockedSkip)
    {
        int sourceBlockId = state.TargetBlockId;
        bool hasGrid = RobotFloorMap.TryGetGrid(robot, out RobotFloorGrid? grid) && grid != null;
        int revision = hasGrid ? grid!.Revision : 0;
        state.MarkTargetBlockFailed(revision, grid);
        SkipCapture capture = BeginSkipCapture(robot, blockedSkip);
        if (sourceBlockId >= 0)
        {
            if (robot.skip != null)
            {
                robot.skip[sourceBlockId] = RobotWorld.Current.TimeSeconds + 60f;
                state.RecordSkipRevision(revision, grid);
            }

            state.TargetBlockId = -1;
        }
        else
        {
            RobotWorld.Current.Skip(robot, robot.target);
            state.RecordSkipRevision(revision, grid);
        }

        EndSkipCapture(robot, capture);
    }
}
