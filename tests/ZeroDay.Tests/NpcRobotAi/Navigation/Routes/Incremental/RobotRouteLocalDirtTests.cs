using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.NpcRobotAi.RobotRouteFixtures;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotRouteLocalDirtTests
{
    [Fact]
    public void NearbyClusterDirtResolvesImmediatelyWithoutGrowingFullFloorBuffer()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 64, 64);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        FillBlockDirt(grid, dirt, bx: 4, by: 4, value: 0.45f);
        FillBlockDirt(grid, dirt, bx: 12, by: 12, value: 0.90f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 start = grid.CellCentre(13, 16);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(16);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        Assert.True(found);
        Assert.Equal(4 * blocksW + 4, result.BlockId);
        Assert.Equal(0, buffer.Capacity);
        Assert.NotEmpty(waypoints);
        Assert.True(result.RouteDistance < 0.35f);
    }

    [Fact]
    public void WallBetweenStartAndNearbyDirtIsNeverClippedAndFallsBackWhenDetourExceedsCap()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 64, 64);
        // Solid shelf wall across x in [0.25, 3.50], y in [1.10, 1.35] (cells y = 17..21).
        grid.MarkObstacleRect(0.25f, 1.10f, 3.50f, 1.35f);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        // Dirt directly across the wall at block (6, 6) -> cells x=[24..27], y=[24..27].
        FillBlockDirt(grid, dirt, bx: 6, by: 6, value: 0.60f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 start = grid.CellCentre(25, 13);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(16);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool localFound = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out _
        );

        Assert.False(localFound);
        Assert.Equal(0, buffer.Capacity);

        // Full floor Dijkstra still finds the legal detour around the shelf end.
        bool fullFound = RobotRoutePlanner.TryFindNearestDirt(
            grid,
            buffer,
            new DirtGridSnapshot(dirt, floor, blocksW, blocksH),
            in request,
            waypoints,
            out DirtTargetResult fullResult
        );
        Assert.True(fullFound);
        Assert.Equal(6 * blocksW + 6, fullResult.BlockId);
        AssertWaypointsAvoidObstacles(grid, start, waypoints);
    }

    [Fact]
    public void ShortObstacleDetourInsideLocalCapRoutesCleanlyAroundWall()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 48, 48, chassisRadius: 0.06f);
        // Narrow pillar blocking straight line from (15, 16) to block (5, 4) (cells x=20..23, y=16..19).
        grid.MarkObstacleRect(1.06f, 0.94f, 1.18f, 1.12f);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        FillBlockDirt(grid, dirt, bx: 5, by: 4, value: 0.50f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 start = grid.CellCentre(14, 16);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(16);
        var request = new DirtSearchRequest(start, minBlockDirt: 0.08f);

        bool found = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult result
        );

        Assert.True(found);
        Assert.Equal(4 * blocksW + 5, result.BlockId);
        Assert.False(grid.CanTraverseSegment(start, result.StandPoint));
        AssertWaypointsAvoidObstacles(grid, start, waypoints);
    }

    [Fact]
    public void HonorsMinDirtSkipAndDeferredStandExclusions()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 48, 48);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        int belowThresholdBlock = 4 * blocksW + 4;
        int skippedBlock = 4 * blocksW + 5;
        int eligibleBlock = 5 * blocksW + 4;
        FillBlockDirt(grid, dirt, bx: 4, by: 4, value: 0.05f);
        FillBlockDirt(grid, dirt, bx: 5, by: 4, value: 0.40f);
        FillBlockDirt(grid, dirt, bx: 4, by: 5, value: 0.35f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 start = grid.CellCentre(19, 19);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(16);
        var request = new DirtSearchRequest(
            start,
            minBlockDirt: 0.08f,
            isBlockSkipped: id => id == skippedBlock
        );

        bool firstFound = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult first
        );
        Assert.True(firstFound);
        Assert.Equal(eligibleBlock, first.BlockId);
        Assert.NotEqual(belowThresholdBlock, first.BlockId);

        // Deferring the chosen stand cell must force picking a different stand cell.
        bool secondFound = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            buffer,
            snapshot,
            in request,
            waypoints,
            out DirtTargetResult second,
            isStandDeferred: (block, stand) =>
                block == first.BlockId && stand == first.StandCellIndex
        );
        Assert.True(secondFound);
        Assert.Equal(eligibleBlock, second.BlockId);
        Assert.NotEqual(first.StandCellIndex, second.StandCellIndex);
    }

    [Fact]
    public void WarmedStructFilterLocalSearchAllocatesZeroBytes()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 64, 64);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        FillBlockDirt(grid, dirt, bx: 5, by: 5, value: 0.45f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 start = grid.CellCentre(17, 20);
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(16);
        var filter = new NoSkipFilter();

        // Warm JIT & list capacities.
        Assert.True(
            RobotRoutePlanner.TryFindLocalDirt(
                grid,
                buffer,
                snapshot,
                start,
                0.08f,
                0.65f,
                0.165f,
                ref filter,
                waypoints,
                out _
            )
        );

        long before = GC.GetAllocatedBytesForCurrentThread();
        bool found = RobotRoutePlanner.TryFindLocalDirt(
            grid,
            buffer,
            snapshot,
            start,
            0.08f,
            0.65f,
            0.165f,
            ref filter,
            waypoints,
            out DirtTargetResult result
        );
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.True(found);
        Assert.Equal(5 * blocksW + 5, result.BlockId);
        Assert.Equal(0, allocated);
        Assert.Equal(0, buffer.Capacity);
    }

    [Fact]
    public void StrandedStartBetweenTwoWallsNeverEmitsWallCrossingConnectorOnLocalOrFullPlanner()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 64, 64);
        grid.MarkObstacleRect(0.72f, 0.1f, 0.80f, 3.9f);
        grid.MarkObstacleRect(1.08f, 0.1f, 1.12f, 3.9f);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        FillBlockDirt(grid, dirt, bx: 5, by: 5, value: 0.45f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 strandedStart = grid.CellCentre(16, 20);
        Assert.False(grid.IsPointWalkable(strandedStart));
        var buffer = new RobotRouteSearchBuffer();
        var waypoints = new List<Vector2>(16);
        var request = new DirtSearchRequest(
            strandedStart,
            minBlockDirt: 0.08f,
            startSnapRadius: 0.65f,
            brushRadius: 0.165f
        );

        Assert.False(
            RobotRoutePlanner.TryFindLocalDirt(grid, buffer, snapshot, in request, waypoints, out _)
        );
        Assert.Empty(waypoints);

        var job = new RobotRoutePlanner.RouteJob(grid, buffer, snapshot, in request);
        Assert.Equal(RouteStatus.NoRoute, job.Step(10_000));
        Assert.Empty(job.Waypoints);

        Assert.False(
            RobotRoutePlanner.TryFindNearestDirt(
                grid,
                buffer,
                new DirtGridSnapshot(dirt, floor, blocksW, blocksH),
                in request,
                waypoints,
                out _
            )
        );
        Assert.Empty(waypoints);
    }

    [Fact]
    public void LegalEscapeFromErodedMarginProducesSupportedNonSolidFirstSegmentOnBothPlanners()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0f, 0f, 48, 48);
        grid.MarkObstacleRect(0.20f, 0.50f, 0.6188f, 1.50f);
        var (dirt, floor, blocksW, blocksH) = CreateCleanDirtArrays(grid);
        FillBlockDirt(grid, dirt, bx: 4, by: 4, value: 0.45f);
        RobotDirtIndex.Snapshot snapshot = BuildIndexSnapshot(grid, dirt, floor, blocksW, blocksH);

        Vector2 marginStart = new(0.7938f, 1.00f);
        Assert.False(grid.IsPointWalkable(marginStart));
        var buffer = new RobotRouteSearchBuffer();
        var localWaypoints = new List<Vector2>(16);
        var request = new DirtSearchRequest(
            marginStart,
            minBlockDirt: 0.08f,
            startSnapRadius: 0.65f,
            brushRadius: 0.165f
        );

        Assert.True(
            RobotRoutePlanner.TryFindLocalDirt(
                grid,
                buffer,
                snapshot,
                in request,
                localWaypoints,
                out _
            )
        );
        Assert.NotEmpty(localWaypoints);
        Assert.True(grid.HasUnobstructedSupportSegment(marginStart, localWaypoints[0]));

        var job = new RobotRoutePlanner.RouteJob(grid, buffer, snapshot, in request);
        Assert.Equal(RouteStatus.Found, job.Step(10_000));
        Assert.NotEmpty(job.Waypoints);
        Assert.True(grid.HasUnobstructedSupportSegment(marginStart, job.Waypoints[0]));
    }

    private static RobotDirtIndex.Snapshot BuildIndexSnapshot(
        RobotFloorGrid grid,
        float[] dirt,
        bool[] floor,
        int blocksW,
        int blocksH
    )
    {
        var index = new RobotDirtIndex(grid.Width, grid.Height, blocksW, blocksH);
        return index.Update(
            new DirtGridSnapshot(dirt, floor, blocksW, blocksH),
            0,
            0,
            grid.Width - 1,
            grid.Height - 1
        );
    }

    private static void AssertWaypointsAvoidObstacles(
        RobotFloorGrid grid,
        Vector2 start,
        List<Vector2> waypoints
    )
    {
        Vector2 prev = start;
        foreach (Vector2 next in waypoints)
        {
            Assert.True(grid.IsPointWalkable(next));
            Assert.True(grid.CanTraverseSegment(prev, next));
            prev = next;
        }
    }

    private readonly struct NoSkipFilter : IDirtStandFilter
    {
        public bool IsBlockSkipped(int blockId) => false;

        public bool IsStandDeferred(int blockId, int standCellIndex) => false;
    }
}
