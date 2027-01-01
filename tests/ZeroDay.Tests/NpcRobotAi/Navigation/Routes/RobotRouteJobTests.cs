using System;
using System.Collections.Generic;
using System.Numerics;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Xunit;
using static DojinshiShop.ZeroDay.Tests.NpcRobotAi.RobotRouteFixtures;

namespace DojinshiShop.ZeroDay.Tests.NpcRobotAi;

public sealed class RobotRouteJobTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(32)]
    public void IndexedSearchMatchesExhaustiveRankingAndWaypointsAtEverySliceSize(int slice)
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0, 0, 48, 48);
        grid.MarkObstacleRect(1.20f, 0.06f, 1.40f, 1.70f);
        var dirt = new float[grid.CellCount];
        var floor = new bool[grid.CellCount];
        Array.Fill(floor, true);
        SetBlock(grid, dirt, 7, 2, 0.41f);
        SetBlock(grid, dirt, 6, 8, 0.14f);
        SetBlock(grid, dirt, 10, 8, 0.14f);
        var source = new DirtGridSnapshot(dirt, floor, 12, 12);
        var request = new DirtSearchRequest(new Vector2(0.91f, 0.67f), 0.08f);
        var expected = new List<Vector2>();
        Assert.True(
            RobotRoutePlanner.TryFindNearestDirt(
                grid,
                new RobotRouteSearchBuffer(),
                source,
                in request,
                expected,
                out DirtTargetResult target
            )
        );
        RobotDirtIndex.Snapshot snapshot = new RobotDirtIndex(48, 48, 12, 12).Update(
            source,
            0,
            0,
            47,
            47
        );
        var job = new RobotRoutePlanner.RouteJob(
            grid,
            new RobotRouteSearchBuffer(),
            snapshot,
            in request
        );

        RouteStatus status = Run(job, slice);

        Assert.Equal(RouteStatus.Found, status);
        Assert.Equal(target, job.Target);
        Assert.Equal(expected, job.Waypoints);
    }

    [Fact]
    public void SearchFinishesWithNoRouteWhenDirtIsInAnotherComponent()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0, 0, 40, 40);
        grid.MarkObstacleRect(1.20f, 0, 1.30f, 2.50f);
        var dirt = new float[grid.CellCount];
        var floor = new bool[grid.CellCount];
        Array.Fill(floor, true);
        SetBlock(grid, dirt, 7, 5, 1f);
        var source = new DirtGridSnapshot(dirt, floor, 10, 10);
        RobotDirtIndex.Snapshot snapshot = new RobotDirtIndex(40, 40, 10, 10).Update(
            source,
            0,
            0,
            39,
            39
        );
        var request = new DirtSearchRequest(new Vector2(0.5f, 1.30f), 0.08f);
        var job = new RobotRoutePlanner.RouteJob(
            grid,
            new RobotRouteSearchBuffer(),
            snapshot,
            in request
        );

        RouteStatus status = Run(job, 11);

        Assert.Equal(RouteStatus.NoRoute, status);
        Assert.Empty(job.Waypoints);
    }

    [Fact]
    public void PendingPathRejectsDifferentGridWithTheSameRevision()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0, 0, 40, 40);
        RobotFloorGrid replacement = BuildOpenRectGrid(0, 0, 40, 40);
        var start = new Vector2(0.50f, 0.50f);
        var job = new RobotRoutePlanner.RouteJob(
            grid,
            new RobotRouteSearchBuffer(),
            start,
            new Vector2(2.0f, 2.0f),
            0.65f,
            0.14f
        );
        Assert.Equal(RouteStatus.Pending, job.Step(1));
        Assert.Equal(grid.Revision, replacement.Revision);

        bool matches = job.Matches(replacement, start);

        Assert.False(matches);
    }

    [Fact]
    public void TransientBlockInvalidatesPendingPathAndOnlyCountsNewlyBlockedCells()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0, 0, 40, 40);
        var start = new Vector2(0.50f, 0.50f);
        var job = new RobotRoutePlanner.RouteJob(
            grid,
            new RobotRouteSearchBuffer(),
            start,
            new Vector2(2.0f, 2.0f),
            0.65f,
            0.14f
        );
        Assert.Equal(RouteStatus.Pending, job.Step(1));
        int revision = grid.Revision;

        grid.MarkWalkableBlocked(18, 18);
        grid.MarkWalkableBlocked(18, 18);
        RouteStatus status = job.Step(1);

        Assert.Equal(RouteStatus.NoRoute, status);
        Assert.Equal(revision, grid.Revision);
        Assert.Equal(1, grid.TransientEpoch);
    }

    [Fact]
    public void DirtIndexRecomputesBlockMeanWhenFloorMaskExpandsDuringUnrelatedDirtyRect()
    {
        const int width = 16;
        const int height = 16;
        var dirt = new float[width * height];
        var floor = new bool[width * height];
        Array.Fill(floor, true);
        // Block (0, 0): 12 floor cells with total dirt 1.0 => mean 1/12 = 0.0833 (> 0.08).
        SetFloorSpan(floor, width, x0: 0, y: 3, count: 4, value: false);

        dirt[0] = 1.0f;
        var index = new RobotDirtIndex(width, height, blocksW: 4, blocksH: 4);
        RobotDirtIndex.Snapshot initial = index.Update(
            new DirtGridSnapshot(dirt, floor, 4, 4),
            0,
            0,
            width - 1,
            height - 1
        );
        Assert.InRange(initial.BlockMean(0), 0.083f, 0.084f);

        // Floor expansion enables the remaining 4 cells in block (0, 0) (mean drops to 1/16 = 0.0625),
        // while a dirty rect update only reports an unrelated cell in block (2, 2).
        SetFloorSpan(floor, width, x0: 0, y: 3, count: 4, value: true);

        dirt[8 * width + 8] = 0.04f;
        RobotDirtIndex.Snapshot updated = index.Update(
            new DirtGridSnapshot(dirt, floor, 4, 4),
            8,
            8,
            8,
            8
        );

        Assert.Equal(0.0625f, updated.BlockMean(0), precision: 6);
        Assert.True(updated.BlockMean(0) < 0.08f);
    }

    private static void SetFloorSpan(
        bool[] floor,
        int width,
        int x0,
        int y,
        int count,
        bool value
    ) => Array.Fill(floor, value, y * width + x0, count);

    [Fact]
    public void PendingRouteJobDefersBufferAllocationUntilFirstSearchStep()
    {
        RobotFloorGrid grid = BuildOpenRectGrid(0, 0, 169, 186);
        var dirt = new float[grid.CellCount];
        var floor = new bool[grid.CellCount];
        Array.Fill(floor, true);
        SetBlock(grid, dirt, 20, 20, 0.50f);
        RobotDirtIndex.Snapshot snapshot = new RobotDirtIndex(169, 186, 43, 47).Update(
            new DirtGridSnapshot(dirt, floor, 43, 47),
            0,
            0,
            168,
            185
        );
        var buffer = new RobotRouteSearchBuffer();
        var request = new DirtSearchRequest(new Vector2(0.50f, 0.50f), 0.08f);
        var job = new RobotRoutePlanner.RouteJob(grid, buffer, snapshot, in request);

        Assert.Equal(RouteStatus.Pending, job.Step(0));
        Assert.Equal(0, buffer.Capacity);

        Assert.Equal(RouteStatus.Pending, job.Step(1));
        Assert.Equal(169 * 186, buffer.Capacity);
    }

    private static RouteStatus Run(RobotRoutePlanner.RouteJob job, int operations)
    {
        for (int i = 0; i < 50_000; i++)
        {
            RouteStatus status = job.Step(operations);
            if (status != RouteStatus.Pending)
            {
                return status;
            }

            Assert.Empty(job.Waypoints);
        }

        return RouteStatus.Pending;
    }

    private static void SetBlock(RobotFloorGrid grid, float[] dirt, int bx, int by, float amount)
    {
        for (int y = by * 4; y < by * 4 + 4; y++)
        {
            for (int x = bx * 4; x < bx * 4 + 4; x++)
            {
                dirt[grid.Index(x, y)] = amount;
            }
        }
    }
}
