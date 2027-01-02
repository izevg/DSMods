using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public static partial class RobotRoutePlanner
{
    private static void BuildSmoothedWaypoints(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        Vector2 startPlan,
        Vector2 goalPlan,
        int goalIdx,
        IList<Vector2> outputWaypoints
    )
    {
        List<Vector2> raw = buffer.RawPath;
        raw.Clear();

        int cursor = goalIdx;
        while (cursor >= 0)
        {
            raw.Add(grid.CellCentre(cursor % grid.Width, cursor / grid.Width));
            cursor = buffer.GetParent(cursor);
        }

        raw.Reverse();
        SmoothRawPath(grid, startPlan, goalPlan, raw, outputWaypoints);
    }

    private static void SmoothRawPath(
        RobotFloorGrid grid,
        Vector2 startPlan,
        Vector2 goalPlan,
        List<Vector2> raw,
        IList<Vector2> outputWaypoints
    )
    {
        if (raw.Count == 0)
        {
            outputWaypoints.Add(goalPlan);
            return;
        }

        if (grid.CanTraverseSegment(startPlan, raw[0]))
        {
            raw[0] = startPlan;
        }
        else if (!grid.HasUnobstructedSupportSegment(startPlan, raw[0]))
        {
            outputWaypoints.Clear();
            return;
        }
        else if (Vector2.DistanceSquared(startPlan, raw[0]) > 0.0004f)
        {
            outputWaypoints.Add(raw[0]);
        }

        if (grid.CanTraverseSegment(raw[^1], goalPlan))
        {
            raw[^1] = goalPlan;
        }

        int anchor = 0;
        while (anchor < raw.Count - 1)
        {
            int farthest = anchor + 1;
            for (int j = raw.Count - 1; j > anchor + 1; j--)
            {
                if (grid.CanTraverseSegment(raw[anchor], raw[j]))
                {
                    farthest = j;
                    break;
                }
            }

            outputWaypoints.Add(raw[farthest]);
            anchor = farthest;
        }

        if (outputWaypoints.Count == 0)
        {
            outputWaypoints.Add(goalPlan);
        }
    }

    private static float ComputePolylineLength(Vector2 start, IList<Vector2> waypoints)
    {
        float total = 0f;
        Vector2 prev = start;
        for (int i = 0; i < waypoints.Count; i++)
        {
            total += Vector2.Distance(prev, waypoints[i]);
            prev = waypoints[i];
        }

        return total;
    }
}
