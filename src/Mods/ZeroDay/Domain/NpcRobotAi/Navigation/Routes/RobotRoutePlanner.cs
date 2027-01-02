using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public static partial class RobotRoutePlanner
{
    private const float Sqrt2 = 1.41421356f;

    private static readonly int[] NeighborDx = [1, -1, 0, 0, 1, 1, -1, -1];

    private static readonly int[] NeighborDy = [0, 0, 1, -1, 1, -1, 1, -1];

    private static readonly float[] NeighborCost = [1f, 1f, 1f, 1f, Sqrt2, Sqrt2, Sqrt2, Sqrt2];

    public static bool TryFindPath(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        Vector2 startPlan,
        Vector2 goalPlan,
        IList<Vector2> outputWaypoints,
        out float routeDistance,
        float startSnapRadius = 0.25f,
        float goalSnapRadius = 0.14f
    )
    {
        outputWaypoints.Clear();
        routeDistance = 0f;

        if (
            !grid.TryFindReachableWalkable(startPlan, startSnapRadius, out int scx, out int scy)
            || !grid.TryFindNearestWalkable(goalPlan, goalSnapRadius, out int gcx, out int gcy)
        )
        {
            return false;
        }

        int startIdx = grid.Index(scx, scy);
        int goalIdx = grid.Index(gcx, gcy);
        if (startIdx == goalIdx)
        {
            Vector2 targetPoint = grid.CanTraverseSegment(startPlan, goalPlan)
                ? goalPlan
                : grid.CellCentre(gcx, gcy);
            outputWaypoints.Add(targetPoint);
            routeDistance = Vector2.Distance(startPlan, targetPoint);
            return true;
        }

        if (!RunSingleGoalAStar(grid, buffer, startIdx, goalIdx, gcx, gcy))
        {
            return false;
        }

        Vector2 finalGoal = grid.IsPointWalkable(goalPlan) ? goalPlan : grid.CellCentre(gcx, gcy);
        BuildSmoothedWaypoints(grid, buffer, startPlan, finalGoal, goalIdx, outputWaypoints);
        routeDistance = ComputePolylineLength(startPlan, outputWaypoints);
        return outputWaypoints.Count > 0;
    }

    public static bool TryFindNearestConnectedWalkable(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        Vector2 invalidPlan,
        Vector2 anchorPlan,
        out Vector2 safePlan,
        float anchorSnapRadius = 0.35f
    )
    {
        safePlan = default;
        if (!grid.TryFindNearestWalkable(anchorPlan, anchorSnapRadius, out int acx, out int acy))
        {
            return false;
        }

        int anchorIdx = grid.Index(acx, acy);
        buffer.BeginSearch(grid.CellCount);
        buffer.SetState(anchorIdx, 0f, -1);
        buffer.HeapPush(anchorIdx, 0f);

        int bestCell = -1;
        float bestDistSq = float.PositiveInfinity;

        while (buffer.HeapHasItems)
        {
            buffer.HeapPop(out int current, out float currentDist);
            if (currentDist > buffer.GetDist(current) + 1e-5f)
            {
                continue;
            }

            int cx = current % grid.Width;
            int cy = current / grid.Width;
            Vector2 centre = grid.CellCentre(cx, cy);
            float distSq = Vector2.DistanceSquared(centre, invalidPlan);
            if (
                distSq < bestDistSq - 1e-6f
                || (MathF.Abs(distSq - bestDistSq) <= 1e-6f && current < bestCell)
            )
            {
                bestDistSq = distSq;
                bestCell = current;
            }

            ExpandNeighbors(grid, buffer, current, cx, cy, currentDist, goalCx: -1, goalCy: -1);
        }

        if (bestCell < 0)
        {
            return false;
        }

        safePlan = grid.CellCentre(bestCell % grid.Width, bestCell / grid.Width);
        return true;
    }

    private static bool RunSingleGoalAStar(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        int startIdx,
        int goalIdx,
        int goalCx,
        int goalCy
    )
    {
        buffer.BeginSearch(grid.CellCount);
        buffer.SetState(startIdx, 0f, -1);
        int startCx = startIdx % grid.Width;
        int startCy = startIdx / grid.Width;
        buffer.HeapPush(startIdx, OctileDistance(startCx, startCy, goalCx, goalCy));

        while (buffer.HeapHasItems)
        {
            buffer.HeapPop(out int current, out float fScore);
            float gScore = buffer.GetDist(current);
            int cx = current % grid.Width;
            int cy = current / grid.Width;
            if (fScore > gScore + OctileDistance(cx, cy, goalCx, goalCy) + 1e-4f)
            {
                continue;
            }

            if (current == goalIdx)
            {
                return true;
            }

            ExpandNeighbors(grid, buffer, current, cx, cy, gScore, goalCx, goalCy);
        }

        return false;
    }

    private static bool RunMultiGoalDijkstra(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        int startIdx,
        out int bestCell,
        out float bestDist
    )
    {
        buffer.BeginSearch(grid.CellCount);
        buffer.SetState(startIdx, 0f, -1);
        buffer.HeapPush(startIdx, 0f);

        bestCell = -1;
        bestDist = float.PositiveInfinity;
        float bestDirt = -1f;
        int bestBlockId = int.MaxValue;

        while (buffer.HeapHasItems)
        {
            buffer.HeapPop(out int current, out float dist);
            if (dist > buffer.GetDist(current) + 1e-5f)
            {
                continue;
            }

            if (bestCell >= 0 && dist > bestDist + TieEpsilonCells)
            {
                break;
            }

            if (buffer.HasGoal(current))
            {
                float candidateDirt = buffer.GoalDirt(current);
                int candidateBlock = buffer.GoalBlockId(current);
                if (
                    IsBetterGoal(
                        dist,
                        candidateDirt,
                        candidateBlock,
                        bestCell,
                        bestDist,
                        bestDirt,
                        bestBlockId
                    )
                )
                {
                    bestCell = current;
                    bestDist = dist;
                    bestDirt = candidateDirt;
                    bestBlockId = candidateBlock;
                }
            }

            int cx = current % grid.Width;
            int cy = current / grid.Width;
            ExpandNeighbors(grid, buffer, current, cx, cy, dist, goalCx: -1, goalCy: -1);
        }

        return bestCell >= 0;
    }

    private static void ExpandNeighbors(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        int current,
        int cx,
        int cy,
        float currentDist,
        int goalCx,
        int goalCy
    )
    {
        for (int i = 0; i < 8; i++)
        {
            int dx = NeighborDx[i];
            int dy = NeighborDy[i];
            int nx = cx + dx;
            int ny = cy + dy;

            bool allowed = i < 4 ? grid.IsWalkable(nx, ny) : grid.CanStepDiagonal(cx, cy, dx, dy);
            if (!allowed)
            {
                continue;
            }

            int nIdx = grid.Index(nx, ny);
            float nextDist = currentDist + NeighborCost[i];
            if (nextDist + 1e-5f < buffer.GetDist(nIdx))
            {
                buffer.SetState(nIdx, nextDist, current);
                float priority =
                    goalCx >= 0 ? nextDist + OctileDistance(nx, ny, goalCx, goalCy) : nextDist;
                buffer.HeapPush(nIdx, priority);
            }
        }
    }

    private static float OctileDistance(int x0, int y0, int x1, int y1)
    {
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int diag = Math.Min(dx, dy);
        return Math.Max(dx, dy) + (Sqrt2 - 1f) * diag;
    }
}
