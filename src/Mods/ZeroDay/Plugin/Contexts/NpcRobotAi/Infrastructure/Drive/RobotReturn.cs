using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game.Cleaning;
using UnityEngine;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.Contexts.NpcRobotAi;

internal static class RobotReturn
{
    private const float ReturnStartSnapRadius = 0.65f;
    private const float ReturnExitSnapRadius = 0.14f;
    private const float ExhaustedRetryBackoffSeconds = 5.0f;

    internal static void Repath(RobotVac robot, RobotRuntime state)
    {
        if (state.RouteKind != RobotRouteKind.Returning || !state.HasPendingRoute)
        {
            state.CancelRoute();
        }

        ResetRoute(robot, state);
        if (TryRouteHome(robot, state, out bool buildPending))
        {
            state.CancelRoute();
            state.ReturnPath.Clear();
            state.ReturnUsingAlternate = false;
            return;
        }

        if (buildPending)
        {
            state.LastRetryTopologyRevision = RobotFloorMap.GetRevision(robot);
            state.ReturnPath.Delay(RobotWorld.Current.TimeSeconds - 1.5f);
            return;
        }

        state.ReturnUsingAlternate = false;
        Vector3 pos = RobotWorld.Current.GetPosition(robot);
        state.Progress.RecordFailedReturnReplan(new Planar(pos.x, pos.z));
        ScheduleRetry(robot, state);
    }

    internal static void TryRetry(RobotVac robot, RobotRuntime state)
    {
        if (state.DeferringForFloorBuild || state.DeferringForDirtRoute || state.DetourPending)
        {
            state.CancelRoute();
        }

        if (!state.ReturnPath.Pending)
        {
            if (state.HasPendingRoute)
            {
                Repath(robot, state);
            }

            return;
        }

        int currentRevision = RobotFloorMap.GetRevision(robot);
        bool topologyChanged =
            currentRevision != 0 && currentRevision != state.LastRetryTopologyRevision;
        if (!topologyChanged && !state.ReturnPath.IsDue(RobotWorld.Current.TimeSeconds))
        {
            return;
        }

        if (topologyChanged)
        {
            state.Progress.ResetReturnEpisode();
        }

        Repath(robot, state);
    }

    internal static void HandleObstruction(
        RobotVac robot,
        RobotRuntime state,
        Vector3 position,
        Vector3 blockedGoal
    )
    {
        state.Progress.RecordFailedReturnReplan(new Planar(position.x, position.z));
        Vector3 toward = blockedGoal - position;
        toward.y = 0f;
        if (toward.sqrMagnitude > 0.0004f)
        {
            Vector3 blockedAhead = position + toward.normalized * 0.14f;
            RobotFloorMap.MarkBlockedAhead(robot, blockedAhead);
        }

        if (
            !state.Progress.IsReturnRecoveryExhausted
            && state.TryGetRetreatPosition(robot, position, out Vector3 retreatPos)
            && RobotWorld.Current.CanRoll(
                robot,
                position,
                retreatPos,
                dockLane: false,
                allowOffGridStart: true,
                hasJoinTarget: true,
                joinTarget: retreatPos
            )
        )
        {
            state.CancelRoute();
            state.ReturnUsingAlternate = false;
            ResetRoute(robot, state);
            robot.corners.Add(retreatPos);
            state.JoiningFloorGrid = true;
            state.RetreatingToSafePose = true;
            return;
        }

        PauseForRepath(robot, state);
    }

    internal static void PauseForRepath(RobotVac robot, RobotRuntime state)
    {
        state.CancelRoute();
        state.ReturnUsingAlternate = false;
        ResetRoute(robot, state);
        ScheduleRetry(robot, state);
    }

    internal static bool InDockLane(RobotVac robot, Vector3 position)
    {
        RobotWorld.Current.GetParkPose(robot, out Vector3 park, out Quaternion rotation);
        Vector3 exit = park + rotation * Vector3.forward * RobotVac.ExitDistance;
        return InDockLane(position, park, exit);
    }

    private static void ScheduleRetry(RobotVac robot, RobotRuntime state)
    {
        state.LastRetryTopologyRevision = RobotFloorMap.GetRevision(robot);
        float now = RobotWorld.Current.TimeSeconds;
        if (state.Progress.IsReturnRecoveryExhausted)
        {
            state.ReturnPath.Delay(now + ExhaustedRetryBackoffSeconds - 1.5f);
        }
        else
        {
            state.ReturnPath.Delay(now);
        }
    }

    private static void ResetRoute(RobotVac robot, RobotRuntime state)
    {
        robot.mode = RobotVac.Mode.Returning;
        robot.corners.Clear();
        robot.corner = 0;
        robot.waitT = 0f;
        robot.stuckT = 0f;
        robot.stuckFrom = RobotWorld.Current.GetPosition(robot);
        state.JoiningFloorGrid = false;
        state.RetreatingToSafePose = false;
        state.WipeDwellSeconds = 0f;
        state.Progress.Reset();
    }

    private static bool TryRouteHome(RobotVac robot, RobotRuntime state, out bool buildPending)
    {
        buildPending = false;
        Vector3 from = RobotWorld.Current.GetPosition(robot);
        RobotWorld.Current.GetParkPose(robot, out Vector3 park, out Quaternion rotation);
        Vector3 forward = rotation * Vector3.forward;
        Vector3 exit = park + forward * RobotVac.ExitDistance;

        bool inLane = InDockLane(from, park, exit);
        if (inLane && !RobotAvoidance.AtDockExit(AsOffset(from - exit)))
        {
            return TryDock(robot, state, from, park);
        }

        if (!state.ReturnUsingAlternate)
        {
            if (TryPlanFloorRouteToExit(robot, state, from, exit, park, out buildPending))
            {
                return true;
            }

            if (buildPending)
            {
                return false;
            }

            state.ReturnUsingAlternate = true;
        }

        if (
            TryPlanFloorRouteToExit(
                robot,
                state,
                from,
                exit + forward * 0.10f,
                park,
                out buildPending
            )
        )
        {
            return true;
        }

        if (buildPending)
        {
            return false;
        }

        return inLane && TryDock(robot, state, from, park);
    }

    private static bool TryPlanFloorRouteToExit(
        RobotVac robot,
        RobotRuntime state,
        Vector3 from,
        Vector3 candidateExit,
        Vector3 park,
        out bool buildPending
    )
    {
        if (
            !RobotFloorMap.TryPlanPath(
                robot,
                state,
                from,
                candidateExit,
                out buildPending,
                ReturnStartSnapRadius,
                ReturnExitSnapRadius
            )
            || robot.corners.Count == 0
        )
        {
            return false;
        }

        Vector3 finalCorner = robot.corners[robot.corners.Count - 1];
        if (
            !RobotAvoidance.AtDockExit(AsOffset(finalCorner - candidateExit))
            && !InDockLane(robot, finalCorner)
        )
        {
            robot.corners.Clear();
            return false;
        }

        if (!RobotWorld.Current.CanRoll(robot, finalCorner, park, dockLane: true))
        {
            robot.corners.Clear();
            return false;
        }

        if (state.JoiningFloorGrid)
        {
            Vector3 first = robot.corners[0];
            if (
                !RobotWorld.Current.CanRoll(
                    robot,
                    from,
                    first,
                    dockLane: false,
                    allowOffGridStart: true,
                    hasJoinTarget: true,
                    joinTarget: first
                )
            )
            {
                robot.corners.Clear();
                return false;
            }
        }

        return true;
    }

    private static bool TryDock(RobotVac robot, RobotRuntime state, Vector3 from, Vector3 park)
    {
        if (!RobotWorld.Current.CanRoll(robot, from, park, dockLane: true))
        {
            return false;
        }

        state.Progress.ResetReturnEpisode();
        robot.mode = RobotVac.Mode.Docking;
        robot.corners.Add(park);
        return true;
    }

    private static bool InDockLane(Vector3 position, Vector3 park, Vector3 exit) =>
        RobotAvoidance.InDockLane(AsOffset(position - park), AsOffset(exit - park));

    private static System.Numerics.Vector3 AsOffset(Vector3 value) =>
        new(value.x, value.y, value.z);
}
