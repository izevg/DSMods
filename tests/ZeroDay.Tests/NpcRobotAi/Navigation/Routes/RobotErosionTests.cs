using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.NpcRobotAi.RobotRouteFixtures;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotErosionTests
{
    [Fact]
    public void SecondFloorStairLipErosionEnforcesSafeCentreLimitAndProjectsFx034Inward()
    {
        RobotFloorGrid grid = BuildStairLanding();

        // Every walkable cell in the landing strip (x >= 5.4) must have centre y <= 6.72 (0.18m erosion from 6.90 lip).
        float maxLandingWalkableY = MeasureWalkableLanding(grid);

        Assert.True(maxLandingWalkableY > 6.0f, "Landing itself should remain usable.");
        Assert.True(
            maxLandingWalkableY <= 6.72f,
            $"Walkable landing centre y={maxLandingWalkableY:F4} violated 6.72m stair-lip safety limit."
        );

        Vector2 fx034Saved = new(6.081664f, 6.937706f);
        Assert.False(grid.IsPointWalkable(fx034Saved));

        var buffer = new RobotRouteSearchBuffer();
        Vector2 dockExit2F = new(2.5f, 3.0f);
        bool recovered = RobotRoutePlanner.TryFindNearestConnectedWalkable(
            grid,
            buffer,
            fx034Saved,
            dockExit2F,
            out Vector2 safe2F
        );

        Assert.True(recovered);
        Assert.True(grid.IsPointWalkable(safe2F));
        Assert.True(safe2F.Y <= 6.72f, $"Recovered pose y={safe2F.Y:F4} exceeded 6.72m stair lip.");

        var returnPath = new List<Vector2>();
        bool canReturn = RobotRoutePlanner.TryFindPath(
            grid,
            buffer,
            safe2F,
            dockExit2F,
            returnPath,
            out _
        );
        Assert.True(canReturn);
        Assert.NotEmpty(returnPath);
    }

    [Fact]
    public void B2MonotonicEscapeAcceptsSubstepsOutOfErodedMarginAndRejectsInvalidMoves()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(originX: 0f, originY: 0f, width: 32, height: 32);
        // Place a fixture ending at x = 0.6188; start at x = 0.7938 is 0.175m from fixture (eroded by 0.18m).
        grid.MarkObstacleRect(0.20f, 0.50f, 0.6188f, 1.50f);

        Vector2 start = new(0.7938f, 1.00f);
        Assert.False(grid.IsPointWalkable(start));
        Assert.True(grid.TryFindNearestWalkable(start, 0.25f, out int safeCx, out int safeCy));
        Vector2 safeTarget = grid.CellCentre(safeCx, safeCy);

        Vector2 forward5mm = start + Vector2.Normalize(safeTarget - start) * 0.005f;
        Vector2 backward5mm = start - Vector2.Normalize(safeTarget - start) * 0.005f;
        Vector2 sideways5mm = start + new Vector2(0f, 0.005f);

        Assert.False(grid.IsPointWalkable(forward5mm));
        Assert.True(grid.CanStepMonotonicEscape(start, forward5mm, safeTarget));
        Assert.False(grid.CanStepMonotonicEscape(start, backward5mm, safeTarget));
        Assert.False(grid.CanStepMonotonicEscape(start, sideways5mm, safeTarget));
    }

    [Fact]
    public void M8IncrementalStaticErosionMatchesMonolithicFinalizeStaticErosion()
    {
        var monolithic = new RobotFloorGrid(originX: 0f, originY: 0f, width: 32, height: 32);
        var incremental = new RobotFloorGrid(originX: 0f, originY: 0f, width: 32, height: 32);

        BuildRowChunkObstacleFixture(monolithic, incremental);

        monolithic.FinalizeStaticErosion();
        FinishInRowChunks(incremental);

        Assert.Equal(monolithic.Revision, incremental.Revision);
        AssertWalkabilityParity(monolithic, incremental);
    }

    [Fact]
    public void R2_4CellChunkedStaticErosionMatchesMonolithicFinalizeStaticErosion()
    {
        var monolithic = new RobotFloorGrid(originX: 0f, originY: 0f, width: 29, height: 23);
        var chunked = new RobotFloorGrid(originX: 0f, originY: 0f, width: 29, height: 23);

        BuildCellChunkObstacleFixture(monolithic, chunked);

        monolithic.FinalizeStaticErosion();
        int cell = FinishInCellChunks(chunked);

        Assert.Equal(chunked.CellCount, cell);
        Assert.Equal(monolithic.Revision, chunked.Revision);
        AssertWalkabilityParity(monolithic, chunked);
    }

    private static RobotFloorGrid BuildStairLanding()
    {
        // Reconstruct 2F landing x in [5.30, 6.40], y in [5.60, 6.90] connected to 2F middle x in [0.20, 5.30].
        var grid = new RobotFloorGrid(originX: 0.2f, originY: 0.2f, width: 100, height: 150);
        grid.BeginStaticBuild();
        for (int cy = 0; cy < grid.Height; cy++)
        {
            float py = grid.CentreY(cy);
            for (int cx = 0; cx < grid.Width; cx++)
            {
                float px = grid.CentreX(cx);
                bool inFront = px >= 0.2f && px <= 6.4f && py >= 0.2f && py <= 5.6f;
                bool inMiddle = px >= 0.2f && px <= 5.3f && py >= 5.6f && py <= 9.4f;
                bool inLandingFlat = px >= 5.30f && px <= 6.4f && py >= 5.6f && py <= 6.90f;
                if (inFront || inMiddle || inLandingFlat)
                {
                    grid.SetFloorSupport(cx, cy, true);
                }
            }
        }

        grid.FinalizeStaticErosion();
        return grid;
    }

    private static float MeasureWalkableLanding(RobotFloorGrid grid)
    {
        float maxLandingWalkableY = 0f;
        for (int cy = 0; cy < grid.Height; cy++)
        {
            for (int cx = 0; cx < grid.Width; cx++)
            {
                if (grid.CentreX(cx) >= 5.4f && grid.IsWalkable(cx, cy))
                {
                    maxLandingWalkableY = MathF.Max(maxLandingWalkableY, grid.CentreY(cy));
                }
            }
        }
        return maxLandingWalkableY;
    }

    private static void BuildRowChunkObstacleFixture(
        RobotFloorGrid monolithic,
        RobotFloorGrid incremental
    )
    {
        monolithic.BeginStaticBuild();
        incremental.BeginStaticBuild();
        for (int cy = 0; cy < 32; cy++)
        {
            for (int cx = 0; cx < 32; cx++)
            {
                bool support = !(cx >= 22 && cy >= 22);
                monolithic.SetFloorSupport(cx, cy, support);
                incremental.SetFloorSupport(cx, cy, support);
                if (cx == 12 && cy is >= 8 and <= 16)
                {
                    monolithic.SetStaticObstacle(cx, cy);
                    incremental.SetStaticObstacle(cx, cy);
                }
            }
        }
    }

    private static void FinishInRowChunks(RobotFloorGrid incremental)
    {
        for (int row = 0; row < 32; row += 7)
        {
            incremental.ProcessStaticErosionRows(row, row + 7);
        }

        incremental.CompleteStaticErosion();
    }

    private static void BuildCellChunkObstacleFixture(
        RobotFloorGrid monolithic,
        RobotFloorGrid chunked
    )
    {
        monolithic.BeginStaticBuild();
        chunked.BeginStaticBuild();
        for (int cy = 0; cy < 23; cy++)
        {
            for (int cx = 0; cx < 29; cx++)
            {
                bool support = !(cx >= 20 && cy >= 17);
                monolithic.SetFloorSupport(cx, cy, support);
                chunked.SetFloorSupport(cx, cy, support);
                if (cx == 11 && cy is >= 6 and <= 14)
                {
                    monolithic.SetStaticObstacle(cx, cy);
                    chunked.SetStaticObstacle(cx, cy);
                }
            }
        }
    }

    private static int FinishInCellChunks(RobotFloorGrid chunked)
    {
        int cell = 0;
        while (cell < chunked.CellCount)
        {
            cell = chunked.ProcessStaticErosionCells(cell, maxCells: 16);
        }

        chunked.CompleteStaticErosion();
        return cell;
    }

    private static void AssertWalkabilityParity(RobotFloorGrid monolithic, RobotFloorGrid chunked)
    {
        for (int cy = 0; cy < monolithic.Height; cy++)
        {
            for (int cx = 0; cx < monolithic.Width; cx++)
            {
                Assert.Equal(monolithic.IsWalkable(cx, cy), chunked.IsWalkable(cx, cy));
            }
        }
    }
}
