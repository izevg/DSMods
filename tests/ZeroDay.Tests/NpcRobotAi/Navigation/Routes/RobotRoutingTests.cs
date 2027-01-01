using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.NpcRobotAi.RobotRouteFixtures;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotRoutingTests
{
    [Fact]
    public void ReproducesFx024NearbyStainBeatingDistantHeavierStain()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 100,
            height: 100
        );
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);

        // Nearby block (13, 16) at plan (3.575, 4.325), mean ~0.153, distance ~0.25m from fx024.
        FillBlockDirt(grid, dirt, bx: 13, by: 16, value: 0.153f);
        // Distant heavier block (12, 7) at plan (3.325, 2.075), mean ~0.342, distance ~2.50m.
        FillBlockDirt(grid, dirt, bx: 12, by: 7, value: 0.342f);

        Vector2 fx024Pos = new(3.696414f, 4.544026f);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(fx024Pos, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        int nearbyBlockId = 16 * blocksW + 13;
        Assert.True(found);
        Assert.Equal(nearbyBlockId, result.BlockId);
        Assert.True(
            result.RouteDistance < 0.40f,
            $"Expected short route, got {result.RouteDistance:F3}m"
        );
        Assert.NotEmpty(waypoints);
    }

    [Fact]
    public void ShortestWalkablePathAroundShelfPicksShorterDetourOverStraightDistance()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 80,
            height: 80
        );
        // Shelf wall separating y < 2.5 from y > 2.7 along x in [1.0, 4.0].
        grid.MarkObstacleRect(1.0f, 2.50f, 4.0f, 2.70f);

        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        // Block A is directly across the shelf (straight ~0.6m, walkable detour > 2.8m).
        FillBlockDirt(grid, dirt, bx: 9, by: 11, value: 0.40f);
        // Block B is on the same side of the shelf (walkable ~1.0m).
        FillBlockDirt(grid, dirt, bx: 13, by: 8, value: 0.16f);

        Vector2 start = new(2.55f, 2.25f);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        int sameSideBlockId = 8 * blocksW + 13;
        Assert.True(found);
        Assert.Equal(sameSideBlockId, result.BlockId);
        Assert.True(result.RouteDistance < 1.35f);
    }

    [Fact]
    public void NoDiagonalCornerCuttingThroughDiagonallyBlockedPinch()
    {
        RobotFloorGrid grid = BuildDiagonalPinch();

        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        bool found = RobotRoutePlanner.TryFindPath(
            grid,
            buffer,
            grid.CellCentre(2, 5),
            grid.CellCentre(9, 6),
            waypoints,
            out _
        );

        Assert.False(found);
        Assert.False(grid.CanStepDiagonal(5, 6, 1, -1));
        Assert.False(grid.CanTraverseSegment(grid.CellCentre(5, 6), grid.CellCentre(6, 5)));
    }

    [Fact]
    public void StringPullingProducesSmoothSafeSegmentsAroundCornerWithoutClipping()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 80,
            height: 80
        );
        // L-shaped obstacle forcing a turn around (2.4, 2.4).
        grid.MarkObstacleRect(1.0f, 1.8f, 2.4f, 2.4f);

        Vector2 start = new(1.4f, 1.2f);
        Vector2 goal = new(1.4f, 3.0f);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();

        bool found = RobotRoutePlanner.TryFindPath(
            grid,
            buffer,
            start,
            goal,
            waypoints,
            out float dist
        );

        Assert.True(found);
        Assert.InRange(waypoints.Count, 2, 6);
        Assert.True(dist > Vector2.Distance(start, goal));

        AssertSafeSegments(grid, start, waypoints);
    }

    [Fact]
    public void UnreachableDirtBehindClosedWallIsNotSelected()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 64,
            height: 64
        );
        // Full dividing wall across x in [0.2, 4.2] at y in [2.0, 2.2].
        grid.MarkObstacleRect(0.2f, 2.0f, 4.2f, 2.2f);

        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        // Dirt only on far side (y > 2.6).
        FillBlockDirt(grid, dirt, bx: 8, by: 12, value: 0.50f);

        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(new Vector2(2.0f, 1.2f), minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out _
        );

        Assert.False(found);
        Assert.Empty(waypoints);
    }

    [Fact]
    public void ShelfAdjacentDirtyBlockIsReachableFromSafeCentreWithinBrushRadius()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 64,
            height: 64
        );
        // Shelf ends at x = 2.20; cells in [2.20, 2.38] are flat floor but eroded from robot centres.
        grid.MarkObstacleRect(1.50f, 1.50f, 2.20f, 2.80f);

        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        // Place dirt at x = 2.29, 0.09 m from the shelf wall, within the erosion band and brush reach.
        Assert.True(grid.TryCellOf(2.29f, 2.15f, out int dcx, out int dcy));
        Assert.False(grid.IsWalkable(dcx, dcy));
        int bx = dcx / 4;
        int by = dcy / 4;
        DirtyShelfColumn(grid, dirt, dcx, by);

        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(new Vector2(3.0f, 2.15f), minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        Assert.True(found);
        Assert.Equal(by * blocksW + bx, result.BlockId);
        Assert.True(grid.IsPointWalkable(result.StandPoint));
        Assert.True(Vector2.Distance(result.StandPoint, grid.CellCentre(dcx, dcy)) <= 0.165f);
    }

    [Fact]
    public void WarmedMultiGoalDijkstraAndPathSearchAllocateZeroBytes()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 64,
            height: 64
        );
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        FillBlockDirt(grid, dirt, bx: 10, by: 10, value: 0.25f);

        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(64);
        Vector2 start = new(1.2f, 1.2f);
        Vector2 goal = new(3.2f, 3.2f);
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        RobotRoutePlanner.TryFindNearestDirt(grid, buffer, snapshot, in request, waypoints, out _);
        RobotRoutePlanner.TryFindPath(grid, buffer, start, goal, waypoints, out _);

        long allocated = MeasureWarmedSearches(grid, buffer, snapshot, in request, waypoints, goal);
        Assert.Equal(0L, allocated);
    }

    [Fact]
    public void M7CloserProductiveContactBeatsFartherStainOnAstra32x32Grid()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(originX: 0f, originY: 0f, width: 32, height: 32);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);

        // Near block (2, 4) = id 34: x 8..11, y 16..19 with 0.18.
        FillBlockDirt(grid, dirt, bx: 2, by: 4, value: 0.18f);
        // Far block (4, 3) = id 28: (16, 12) and (16, 13) with 0.75 (mean 0.09375 >= 0.08).
        dirt[grid.Index(16, 12)] = 0.75f;
        dirt[grid.Index(16, 13)] = 0.75f;

        Vector2 start = grid.CellCentre(11, 12);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        Assert.True(found);
        Assert.Equal(34, result.BlockId);
        Assert.Equal(grid.Index(11, 14), result.StandCellIndex);
        Assert.Equal(0.125f, result.RouteDistance, precision: 4);
    }

    [Fact]
    public void M7ProductiveCurrentPoseIsChosenAtZeroDistance()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(originX: 0f, originY: 0f, width: 32, height: 32);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);

        // Stand cell (11, 14) already reaches dirty cells (11, 16) and (10, 16) within 0.165m.
        FillBlockDirt(grid, dirt, bx: 2, by: 4, value: 0.18f);
        FillBlockDirt(grid, dirt, bx: 4, by: 3, value: 0.75f);

        Vector2 start = grid.CellCentre(11, 14);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        Assert.True(found);
        Assert.Equal(34, result.BlockId);
        Assert.Equal(grid.Index(11, 14), result.StandCellIndex);
        Assert.Equal(0f, result.RouteDistance, precision: 4);
    }

    [Fact]
    public void M7EqualDistanceStandsBreakTiesByHigherCleanableCoverage()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(originX: 0f, originY: 0f, width: 48, height: 48);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);

        // Two blocks symmetrically placed 2 stand-cells above and right of start (24, 24) (exact 0.125m tie).
        FillBlockDirt(grid, dirt, bx: 6, by: 7, value: 0.20f);
        FillBlockDirt(grid, dirt, bx: 7, by: 6, value: 0.60f);

        Vector2 start = grid.CellCentre(24, 24);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>();
        var snapshot = new DirtGridSnapshot(dirt, floor, blocksW, blocksH);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        int heavierBlockId = 6 * blocksW + 7;
        Assert.True(found);
        Assert.Equal(heavierBlockId, result.BlockId);
        Assert.Equal(0.125f, result.RouteDistance, precision: 4);
    }

    private static (float[] Dirt, bool[] Floor, int BlocksW, int BlocksH) CreateCleanDirtArrays(
        RobotFloorGrid grid
    )
    {
        float[] dirt = new float[grid.CellCount];
        bool[] floor = new bool[grid.CellCount];
        for (int cy = 0; cy < grid.Height; cy++)
        {
            for (int cx = 0; cx < grid.Width; cx++)
            {
                floor[grid.Index(cx, cy)] = grid.HasFloorSupport(cx, cy);
            }
        }

        return (dirt, floor, (grid.Width + 3) / 4, (grid.Height + 3) / 4);
    }

    private static void FillBlockDirt(
        RobotFloorGrid grid,
        float[] dirt,
        int bx,
        int by,
        float value
    )
    {
        int x0 = bx * 4;
        int y0 = by * 4;
        int x1 = Math.Min(grid.Width, x0 + 4);
        int y1 = Math.Min(grid.Height, y0 + 4);
        for (int cy = y0; cy < y1; cy++)
        {
            for (int cx = x0; cx < x1; cx++)
            {
                if (grid.HasFloorSupport(cx, cy))
                {
                    dirt[grid.Index(cx, cy)] = value;
                }
            }
        }
    }

    private static RobotFloorGrid BuildDiagonalPinch()
    {
        var grid = new RobotFloorGrid(
            originX: 0f,
            originY: 0f,
            width: 12,
            height: 12,
            cellSize: 0.1f,
            chassisRadius: 0f
        );
        grid.BeginStaticBuild();
        for (int y = 0; y < 12; y++)
        {
            for (int x = 0; x < 12; x++)
            {
                grid.SetFloorSupport(x, y, true);
            }
        }

        // Wall from (5,0)..(5,5) and (6,6)..(6,11): leaves only a diagonal pinch between (5,5) and (6,6).
        for (int y = 0; y <= 5; y++)
        {
            grid.SetStaticObstacle(5, y);
        }

        for (int y = 6; y <= 11; y++)
        {
            grid.SetStaticObstacle(6, y);
        }

        grid.FinalizeStaticErosion();
        return grid;
    }

    private static void AssertSafeSegments(
        RobotFloorGrid grid,
        Vector2 start,
        IReadOnlyList<Vector2> waypoints
    )
    {
        Vector2 prev = start;
        for (int i = 0; i < waypoints.Count; i++)
        {
            Assert.True(
                grid.CanTraverseSegment(prev, waypoints[i]),
                $"Smoothed segment {i} ({prev} -> {waypoints[i]}) clipped an obstacle."
            );
            prev = waypoints[i];
        }
    }

    private static void DirtyShelfColumn(RobotFloorGrid grid, float[] dirt, int dcx, int by)
    {
        for (int cy = by * 4; cy < by * 4 + 4; cy++)
        {
            dirt[grid.Index(dcx, cy)] = 0.40f;
        }
    }

    private static long MeasureWarmedSearches(
        RobotFloorGrid grid,
        RobotRouteSearchBuffer buffer,
        DirtGridSnapshot snapshot,
        in DirtSearchRequest request,
        List<Vector2> waypoints,
        Vector2 goal
    )
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++)
        {
            RobotRoutePlanner.TryFindNearestDirt(
                grid,
                buffer,
                snapshot,
                in request,
                waypoints,
                out _
            );
            RobotRoutePlanner.TryFindPath(grid, buffer, request.StartPlan, goal, waypoints, out _);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        return allocated;
    }
}
