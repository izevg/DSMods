using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public static partial class RobotRoutePlanner
{
    private const int DirtBlockSize = 4;

    private const float TieEpsilonCells = 0.01f;

    private const float MinDirtyCellValue = 0.005f;

    public static bool TryFindNearestDirt(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        DirtGridSnapshot snapshot,
        in DirtSearchRequest request,
        IList<Vector2> outputWaypoints,
        out DirtTargetResult result
    )
    {
        outputWaypoints.Clear();
        result = default;

        if (
            !grid.TryFindReachableWalkable(
                request.StartPlan,
                request.StartSnapRadius,
                out int scx,
                out int scy
            )
        )
        {
            return false;
        }

        int goalCount = MarkEligibleDirtGoals(grid, buffer, snapshot, in request);
        if (goalCount == 0)
        {
            return false;
        }

        int startIdx = grid.Index(scx, scy);
        if (
            !RunMultiGoalDijkstra(grid, buffer, startIdx, out int bestCell, out float bestCellsDist)
        )
        {
            return false;
        }

        int bestCx = bestCell % grid.Width;
        int bestCy = bestCell / grid.Width;
        Vector2 standPoint = grid.CellCentre(bestCx, bestCy);
        BuildSmoothedWaypoints(
            grid,
            buffer,
            request.StartPlan,
            standPoint,
            bestCell,
            outputWaypoints
        );

        float worldDist = bestCellsDist * grid.CellSize;
        result = new DirtTargetResult(
            found: true,
            blockId: buffer.GoalBlockId(bestCell),
            standCellIndex: bestCell,
            standPoint: standPoint,
            routeDistance: worldDist,
            cleanableDirt: buffer.GoalDirt(bestCell)
        );
        return true;
    }

    public static bool TryFindDetourToBlock(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        DirtGridSnapshot snapshot,
        int blockId,
        Vector2 startPlan,
        IList<Vector2> outputWaypoints,
        out DirtTargetResult result,
        float startSnapRadius = 0.65f,
        float brushRadius = 0.165f
    )
    {
        outputWaypoints.Clear();
        result = default;

        if (
            blockId < 0
            || snapshot.BlocksW <= 0
            || blockId >= snapshot.BlocksW * snapshot.BlocksH
            || !grid.TryFindReachableWalkable(startPlan, startSnapRadius, out int scx, out int scy)
        )
        {
            return false;
        }

        int bx = blockId % snapshot.BlocksW;
        int by = blockId / snapshot.BlocksW;
        int brushPadCells = (int)MathF.Ceiling(brushRadius / grid.CellSize);
        float brushRadiusSq = brushRadius * brushRadius;

        buffer.BeginGoals(grid.CellCount);
        int goalCount = MarkStandCellsForBlock(
            grid,
            buffer,
            snapshot,
            bx,
            by,
            blockId,
            brushPadCells,
            brushRadiusSq
        );
        if (goalCount == 0)
        {
            return false;
        }

        int startIdx = grid.Index(scx, scy);
        if (
            !RunMultiGoalDijkstra(grid, buffer, startIdx, out int bestCell, out float bestCellsDist)
        )
        {
            return false;
        }

        int bestCx = bestCell % grid.Width;
        int bestCy = bestCell / grid.Width;
        Vector2 standPoint = grid.CellCentre(bestCx, bestCy);
        BuildSmoothedWaypoints(grid, buffer, startPlan, standPoint, bestCell, outputWaypoints);

        result = new DirtTargetResult(
            found: true,
            blockId: blockId,
            standCellIndex: bestCell,
            standPoint: standPoint,
            routeDistance: bestCellsDist * grid.CellSize,
            cleanableDirt: buffer.GoalDirt(bestCell)
        );
        return true;
    }

    private static bool IsBetterGoal(
        float dist,
        float dirt,
        int blockId,
        int bestCell,
        float bestDist,
        float bestDirt,
        int bestBlockId
    )
    {
        if (bestCell < 0)
        {
            return true;
        }

        if (dist < bestDist - TieEpsilonCells)
        {
            return true;
        }

        if (dist > bestDist + TieEpsilonCells)
        {
            return false;
        }

        if (dirt > bestDirt + 1e-5f)
        {
            return true;
        }

        if (dirt < bestDirt - 1e-5f)
        {
            return false;
        }

        return blockId < bestBlockId;
    }

    private static int MarkEligibleDirtGoals(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        DirtGridSnapshot snapshot,
        in DirtSearchRequest request
    )
    {
        buffer.BeginGoals(grid.CellCount);
        int marked = 0;
        int brushPadCells = (int)MathF.Ceiling(request.BrushRadius / grid.CellSize);
        float brushRadiusSq = request.BrushRadius * request.BrushRadius;

        for (int by = 0; by < snapshot.BlocksH; by++)
        {
            for (int bx = 0; bx < snapshot.BlocksW; bx++)
            {
                int blockId = by * snapshot.BlocksW + bx;
                if (request.IsBlockSkipped != null && request.IsBlockSkipped(blockId))
                {
                    continue;
                }

                float mean = ComputeBlockMean(grid, snapshot, bx, by);
                if (mean < request.MinBlockDirt)
                {
                    continue;
                }

                marked += MarkStandCellsForBlock(
                    grid,
                    buffer,
                    snapshot,
                    bx,
                    by,
                    blockId,
                    brushPadCells,
                    brushRadiusSq
                );
            }
        }

        return marked;
    }

    private static float ComputeBlockMean(
        RobotFloorGrid grid,
        DirtGridSnapshot snapshot,
        int bx,
        int by
    )
    {
        int x0 = bx * DirtBlockSize;
        int y0 = by * DirtBlockSize;
        int x1 = Math.Min(grid.Width, x0 + DirtBlockSize);
        int y1 = Math.Min(grid.Height, y0 + DirtBlockSize);

        float sum = 0f;
        int count = 0;
        for (int cy = y0; cy < y1; cy++)
        {
            int row = cy * grid.Width;
            for (int cx = x0; cx < x1; cx++)
            {
                int idx = row + cx;
                if (snapshot.Floor[idx])
                {
                    sum += snapshot.Dirt[idx];
                    count++;
                }
            }
        }

        return count > 0 ? sum / count : 0f;
    }

    private static int MarkStandCellsForBlock(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        DirtGridSnapshot snapshot,
        int bx,
        int by,
        int blockId,
        int brushPadCells,
        float brushRadiusSq
    )
    {
        int x0 = bx * DirtBlockSize;
        int y0 = by * DirtBlockSize;
        int x1 = Math.Min(grid.Width, x0 + DirtBlockSize);
        int y1 = Math.Min(grid.Height, y0 + DirtBlockSize);

        int candX0 = Math.Max(0, x0 - brushPadCells);
        int candY0 = Math.Max(0, y0 - brushPadCells);
        int candX1 = Math.Min(grid.Width - 1, x1 - 1 + brushPadCells);
        int candY1 = Math.Min(grid.Height - 1, y1 - 1 + brushPadCells);

        int marked = 0;
        for (int wcy = candY0; wcy <= candY1; wcy++)
        {
            for (int wcx = candX0; wcx <= candX1; wcx++)
            {
                if (!grid.IsWalkable(wcx, wcy))
                {
                    continue;
                }

                float cleanable = ScoreBrushCoverage(
                    grid,
                    snapshot,
                    wcx,
                    wcy,
                    x0,
                    y0,
                    x1,
                    y1,
                    brushRadiusSq
                );
                if (cleanable > MinDirtyCellValue)
                {
                    buffer.RecordGoal(grid.Index(wcx, wcy), blockId, cleanable);
                    marked++;
                }
            }
        }

        return marked;
    }

    private static float ScoreBrushCoverage(
        RobotFloorGrid grid,
        DirtGridSnapshot snapshot,
        int wcx,
        int wcy,
        int x0,
        int y0,
        int x1,
        int y1,
        float brushRadiusSq
    )
    {
        float wx = grid.CentreX(wcx);
        float wy = grid.CentreY(wcy);
        float cleanable = 0f;

        for (int dcy = y0; dcy < y1; dcy++)
        {
            float dy = grid.CentreY(dcy) - wy;
            float dySq = dy * dy;
            if (dySq > brushRadiusSq)
            {
                continue;
            }

            int row = dcy * grid.Width;
            for (int dcx = x0; dcx < x1; dcx++)
            {
                int idx = row + dcx;
                if (!snapshot.Floor[idx])
                {
                    continue;
                }

                float d = snapshot.Dirt[idx];
                if (d <= MinDirtyCellValue)
                {
                    continue;
                }

                float dx = grid.CentreX(dcx) - wx;
                if (
                    dx * dx + dySq <= brushRadiusSq
                    && grid.HasUnobstructedBrushLine(wcx, wcy, dcx, dcy)
                )
                {
                    cleanable += d;
                }
            }
        }

        return cleanable;
    }
}
