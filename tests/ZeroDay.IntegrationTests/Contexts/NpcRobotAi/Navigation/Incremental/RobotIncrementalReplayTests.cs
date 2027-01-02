using System;
using System.Diagnostics;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.RobotReplayFixtures;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("RobotProductionReplay")]
public sealed class RobotIncrementalReplayTests
{
    [Fact]
    public void OffsetStandApproachesCleanableDirtWithoutReselectingTheSameStand()
    {
        DirtGrid dirt = OpenDirtGrid(2f);
        dirt.Set(8, 6, 1f);
        dirt.Set(9, 6, 1f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        Planar stand = grid.CellCentre(6, 5);
        Vector3 start = PlanSpace.ToUnity(stand.X - 0.030f, stand.Y, 0.101f);
        Vector3 center = PlanSpace.ToUnity(stand.X, stand.Y, 0.101f);
        RobotVac robot = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        var world = new TestRobotWorld(
            start,
            new Quaternion(0, -0.70710677f, 0, 0.70710677f),
            InitialClockSeconds,
            static (_, _) => true,
            grid
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        Assert.False(RobotFloorMap.HasCleanableDirtUnderBrush(robot, 0.08f));
        Assert.True(RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f));
        Assert.Equal(center.x, robot.target.x, 5);
        Assert.Equal(center.z, robot.target.z, 5);
        int reselections = 0;

        for (int i = 0; i < 40 && dirt.dirt[6 * dirt.w + 8] > 0.27f; i++)
        {
            world.AdvanceFrame(0.030f);
            if (
                RobotDrive.Advance(robot, state, 0.030f, reverse: false)
                && dirt.dirt[6 * dirt.w + 8] > 0.28f
            )
            {
                reselections++;
                RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f);
            }

            Vector2 p = PlanSpace.FromUnity(world.Position);
            dirt.Clean(p.x, p.y, 0.165f, 1.6f * 0.030f);
        }

        Assert.Equal(0, reselections);
        Assert.InRange(MathF.Abs(world.Position.x - center.x), 0f, 0.005f);
        Assert.InRange(dirt.dirt[6 * dirt.w + 8], 0f, 0.27f);
        Assert.Equal(1f, dirt.dirt[6 * dirt.w + 9]);
    }

    [Fact]
    public void TwoRobotsOnOneOwnerResumeIndependentSearchesUnderOneFrameAllowance()
    {
        DirtGrid dirt = OpenDirtGrid(2.5f);
        SeedBlock(dirt, 6, 5, 0.40f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac first = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        RobotVac second = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        second.sys = first.sys;
        long ticks = 0;
        long interval = (long)(0.5 * Stopwatch.Frequency / 1000);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.65f, 0.65f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            timestamp: () => ticks += interval
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        RobotRuntime a = RobotVacState.GetOrCreateState(first);
        RobotRuntime b = RobotVacState.GetOrCreateState(second);

        Assert.False(RobotFloorMap.TryPickNearestDirt(first, a, 0.08f));
        long afterFirst = ticks;
        Assert.False(RobotFloorMap.TryPickNearestDirt(second, b, 0.08f));
        RobotRoutePlanner.RouteJob? firstJob = a.Route;
        Assert.NotNull(firstJob);
        Assert.Null(b.Route);
        Assert.True(b.DeferringForDirtRoute);
        Assert.Equal(afterFirst, ticks);
        Assert.Empty(first.corners);
        Assert.Empty(second.corners);

        // Next frame: deferred second robot gets its turn and creates an independent RouteJob.
        AssertSecondRobotAcquiresIndependentJobOnNextFrame(world, first, second, firstJob, b);

        ResumeBoth(world, first, second);

        Assert.False(a.DeferringForDirtRoute);
        Assert.False(b.DeferringForDirtRoute);
        Assert.NotEmpty(first.corners);
        Assert.Equal(first.corners, second.corners);
    }

    [Fact]
    public void ExplicitDockReturnPreemptsPendingCleaningWithoutPublishingItsCorners()
    {
        DirtGrid dirt = OpenDirtGrid(2.5f);
        SeedBlock(dirt, 6, 5, 0.40f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac robot = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        Vector3 position = PlanSpace.ToUnity(0.65f, 0.65f, 0.101f);
        long ticks = 0;
        var world = new TestRobotWorld(
            position,
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            parkPose: PlanSpace.ToUnity(1.60f, 1.60f, 0.101f),
            timestamp: () => ticks += Stopwatch.Frequency / 500
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        Assert.False(RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f));
        Assert.True(state.DeferringForDirtRoute);

        RobotVacRoutes.GoHome(robot);

        Assert.False(state.DeferringForDirtRoute);
        Assert.Equal(RobotVac.Mode.Returning, robot.mode);
        Assert.Equal(-1, state.TargetBlockId);
    }

    [Fact]
    public void BlockedPreciseApproachDefersOnlyItsStandForAQuarterSecond()
    {
        RobotFloorGrid grid = BuildOpenFloorGrid(0f, 0f, 16, 16);
        var approach = new RobotBrushApproach();
        approach.Sync(grid);
        int stand = grid.Index(6, 5);
        var target = new DirtTargetResult(true, 6, stand, grid.CellCentre(6, 5), 0f, 1f);
        approach.Select(target);
        approach.ObserveWipe(2f);

        Assert.False(approach.RecordStep(blocked: true, seconds: 10f));
        Assert.True(approach.RecordStep(blocked: true, seconds: 10f));

        Assert.True(approach.IsDeferred(6, stand, now: 10.24f, dirt: 2f));
        Assert.False(approach.IsDeferred(6, stand + 1, now: 10.24f, dirt: 2f));
        Assert.False(approach.IsDeferred(6, stand, now: 10.25f, dirt: 2f));
    }

    [Fact]
    public void InactiveDockGoHomeEachTickDoesNotCancelInFlightReturningRoute()
    {
        DirtGrid dirt = OpenDirtGrid(3.5f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac robot = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        long ticks = 0;
        long interval = (long)(0.8 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.45f, 0.45f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            parkPose: PlanSpace.ToUnity(3.00f, 3.00f, 0.101f),
            dockRotation: Quaternion.identity,
            timestamp: () => ticks += interval,
            dockActive: false
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);

        int completedFrame = -1;
        RobotRoutePlanner.RouteJob? initialJob = null;
        for (int frame = 1; frame <= 100; frame++)
        {
            world.AdvanceFrame(Dt);
            // Mirrors CleanSystem.Update calling GoHome before Tick whenever dock is inactive and !Home.
            if (!world.IsDockActive(robot) && !robot.Home)
            {
                RobotVacRoutes.GoHome(robot);
            }

            if (frame == 1)
            {
                Assert.Equal(RobotVac.Mode.Returning, robot.mode);
                Assert.True(state.ReturnPath.Pending);
                initialJob = state.Route;
                Assert.NotNull(initialJob);
            }
            else if (frame == 2)
            {
                Assert.Same(initialJob, state.Route);
            }

            RobotVacLifetime.KeepPassable(robot);
            RobotVacLifetime.TickFinalizer(robot);
            if (!state.ReturnPath.Pending && robot.corners.Count > 0)
            {
                completedFrame = frame;
                break;
            }
        }

        Assert.InRange(completedFrame, 2, 50);
        Assert.NotEmpty(robot.corners);
        Assert.False(state.ReturnPath.Pending);
    }

    [Fact]
    public void LongFrameSecondSubstepDoesNotTreatPendingRetreatRepathOrDockingAsArrival()
    {
        DirtGrid dirt = OpenDirtGrid(3.5f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        Vector3 start = PlanSpace.ToUnity(0.50f, 0.50f, 0.101f);
        Vector3 retreatTarget = PlanSpace.ToUnity(0.505f, 0.50f, 0.101f);
        RobotVac returningRobot = CreateReplayRobot(dirt, RobotVac.Mode.Returning, [retreatTarget]);
        long ticks = 0;
        long interval = (long)(2.0 * Stopwatch.Frequency / 1000.0);
        var returningWorld = new TestRobotWorld(
            start,
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            parkPose: PlanSpace.ToUnity(3.00f, 3.00f, 0.101f),
            dockRotation: Quaternion.identity,
            timestamp: () => ticks += interval
        );
        using (RobotWorld.UseForTest(returningWorld))
        {
            returningWorld.AdvanceFrame(0.06f);
            RobotRuntime state = RobotVacState.GetOrCreateState(returningRobot);
            state.RetreatingToSafePose = true;

            bool arrived = RobotDrive.Advance(returningRobot, state, dt: 0.06f, reverse: false);

            Assert.False(arrived);
            Assert.Equal(RobotVac.Mode.Returning, returningRobot.mode);
            Assert.True(state.ReturnPath.Pending);
            Assert.True(state.HasPendingRoute);
            Assert.Empty(returningRobot.corners);
        }

        Vector3 dockPark = PlanSpace.ToUnity(3.00f, 3.00f, 0.101f);
        Vector3 dockApproach = PlanSpace.ToUnity(3.00f, 3.35f, 0.101f);
        RobotVac dockingRobot = CreateReplayRobot(dirt, RobotVac.Mode.Docking, [dockPark]);
        var dockingWorld = new TestRobotWorld(
            dockApproach,
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => false,
            grid,
            parkPose: dockPark,
            dockRotation: Quaternion.identity
        );
        using (RobotWorld.UseForTest(dockingWorld))
        {
            RobotRuntime dockState = RobotVacState.GetOrCreateState(dockingRobot);
            var approachPlan = new Planar(dockApproach.x, dockApproach.z);
            var parkPlan = new Planar(dockPark.x, dockPark.z);
            dockState.Progress.Observe(
                approachPlan,
                parkPlan,
                cornerIndex: 0,
                dt: 0.01f,
                blocked: true
            );
            dockState.Progress.Observe(
                approachPlan,
                parkPlan,
                cornerIndex: 0,
                dt: RobotProgressTracker.StallDeadlineSeconds - 0.01f,
                blocked: true
            );

            bool arrived = RobotDrive.Advance(dockingRobot, dockState, dt: 0.06f, reverse: true);

            Assert.False(arrived);
            Assert.Equal(RobotVac.Mode.Returning, dockingRobot.mode);
            Assert.True(dockState.ReturnPath.Pending);
            Assert.Empty(dockingRobot.corners);
        }
    }

    [Fact]
    public void RestoreOutsideTickWithDeferredPickTargetPreservesCleaningAcrossTwoRobots()
    {
        DirtGrid dirt = OpenDirtGrid(2.5f);
        SeedBlock(dirt, 6, 5, 0.40f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac first = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        RobotVac second = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        second.sys = first.sys;
        long ticks = 0;
        long interval = (long)(0.5 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.65f, 0.65f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            parkPose: PlanSpace.ToUnity(2.20f, 2.20f, 0.101f),
            timestamp: () => ticks += interval
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        world.AdvanceFrame(Dt);

        // Mirrors RobotVac.Restore (lines 780-782) running outside Tick for two restored robots.
        bool pickedFirst = false;
        RobotVacRoutes.PickTarget(first, 0.08f, ref pickedFirst);
        if (!pickedFirst)
        {
            RobotVacRoutes.GoHome(first);
        }

        bool pickedSecond = false;
        RobotVacRoutes.PickTarget(second, 0.08f, ref pickedSecond);
        if (!pickedSecond)
        {
            RobotVacRoutes.GoHome(second);
        }

        RobotRuntime a = RobotVacState.GetOrCreateState(first);
        RobotRuntime b = RobotVacState.GetOrCreateState(second);
        Assert.False(pickedFirst);
        Assert.False(pickedSecond);
        Assert.Equal(RobotVac.Mode.Cleaning, first.mode);
        Assert.Equal(RobotVac.Mode.Cleaning, second.mode);
        Assert.True(a.DeferringForDirtRoute);
        Assert.True(b.DeferringForDirtRoute);

        ResumeBoth(world, first, second);

        Assert.Equal(RobotVac.Mode.Cleaning, first.mode);
        Assert.Equal(RobotVac.Mode.Cleaning, second.mode);
        Assert.False(a.DeferringForDirtRoute);
        Assert.False(b.DeferringForDirtRoute);
        Assert.NotEmpty(first.corners);
        Assert.NotEmpty(second.corners);
    }

    [Fact]
    public void DirtSourceFloorsMaskExpansionAndUnrelatedSetRecomputesBlockAverageBelowThreshold()
    {
        DirtGrid dirt = OpenDirtGrid(2.0f);
        // Block (1, 1): cells x=[4..7], y=[4..7]. Start with 12 floor cells and 1.0 total dirt => 1/12 = 0.0833.
        for (int cx = 4; cx < 8; cx++)
        {
            dirt.floor[7 * dirt.w + cx] = false;
        }

        dirt.Set(4, 4, 1.0f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac robot = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.50f, 0.50f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        RobotDirtSource source = RobotDirtSource.For(dirt);
        int targetBlock = 1 * dirt.BlocksW + 1;

        RobotDirtIndex.Snapshot before = source.Read(frame: 1);
        Assert.InRange(before.BlockMean(targetBlock), 0.083f, 0.084f);

        // Simulate CleanSystem.Floors expanding the floor mask in block (1, 1) without bumping version,
        // followed by DirtGrid.Set in an unrelated block (3, 3) that bumps version and sets a narrow dirty rect.
        for (int cx = 4; cx < 8; cx++)
        {
            dirt.floor[7 * dirt.w + cx] = true;
        }

        dirt.Set(12, 12, 0.04f);

        RobotDirtIndex.Snapshot after = source.Read(frame: 2);
        Assert.Equal(0.0625f, after.BlockMean(targetBlock), precision: 6);
        Assert.Equal(
            dirt.BlockMean(1, 1, out _, out _),
            after.BlockMean(targetBlock),
            precision: 6
        );

        RobotRuntime state = RobotVacState.GetOrCreateState(robot);
        Assert.False(RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f));
    }

    [Fact]
    public void SecondRobotWithZeroRemainingBudgetDoesNotAllocateLargeSearchBufferOn169x186Grid()
    {
        var dirt = new DirtGrid("1F", 0f, 0f, 169 * DirtGrid.Cell, 186 * DirtGrid.Cell);
        Assert.Equal(169, dirt.w);
        Assert.Equal(186, dirt.h);
        Array.Fill(dirt.floor, true);
        SeedBlock(dirt, 30, 30, 0.45f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac first = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        RobotVac second = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        RobotVac third = CreateReplayRobot(dirt, RobotVac.Mode.Returning, []);
        second.sys = first.sys;
        third.sys = first.sys;
        long ticks = 0;
        long interval = (long)(2.0 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.65f, 0.65f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            parkPose: PlanSpace.ToUnity(8.0f, 8.0f, 0.101f),
            timestamp: () => ticks += interval
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        world.AdvanceFrame(Dt);
        RobotRuntime a = RobotVacState.GetOrCreateState(first);
        RobotRuntime b = RobotVacState.GetOrCreateState(second);
        RobotRuntime c = RobotVacState.GetOrCreateState(third);

        Assert.False(RobotFloorMap.TryPickNearestDirt(first, a, 0.08f));
        Assert.Equal(169 * 186, a.RouteBuffer.Capacity);

        long beforeSecond = GC.GetAllocatedBytesForCurrentThread();
        bool secondPicked = RobotFloorMap.TryPickNearestDirt(second, b, 0.08f);
        long secondAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeSecond;

        long beforeThird = GC.GetAllocatedBytesForCurrentThread();
        bool thirdPlanned = RobotFloorMap.TryPlanPath(
            third,
            c,
            world.Position,
            PlanSpace.ToUnity(8.0f, 8.0f, 0.101f),
            out bool thirdPending
        );
        long thirdAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeThird;

        Assert.False(secondPicked);
        Assert.Equal(0, b.RouteBuffer.Capacity);
        Assert.True(
            secondAllocated < 16 * 1024,
            $"Second robot allocated {secondAllocated} bytes when remaining frame budget was zero."
        );
        Assert.False(thirdPlanned);
        Assert.True(thirdPending);
        Assert.Equal(0, c.RouteBuffer.Capacity);
        Assert.True(
            thirdAllocated < 16 * 1024,
            $"Returning robot allocated {thirdAllocated} bytes when remaining frame budget was zero."
        );
    }

    [Fact]
    public void ColdSecondFloor169x186GridWithZeroRemainingBudgetDefersWithoutAllocatingDirtIndex()
    {
        var dirt1F = new DirtGrid("1F", 0f, 0f, 169 * DirtGrid.Cell, 186 * DirtGrid.Cell);
        var dirt2F = new DirtGrid("2F", 0f, 0f, 169 * DirtGrid.Cell, 186 * DirtGrid.Cell);
        Array.Fill(dirt1F.floor, true);
        Array.Fill(dirt2F.floor, true);
        SeedBlock(dirt1F, 30, 30, 0.45f);
        SeedBlock(dirt2F, 10, 10, 0.45f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt1F.x0, dirt1F.y0, dirt1F.w, dirt1F.h);

        RobotVac robot1F = CreateReplayRobot(dirt1F, RobotVac.Mode.Cleaning, []);
        robot1F.sys.grids["2F"] = dirt2F;
        RobotVac robot2F = CreateReplayRobot(dirt2F, RobotVac.Mode.Cleaning, []);
        robot2F.sys = robot1F.sys;
        robot2F.dock.record = new FixtureRecord { level = "2F" };

        long ticks = 0;
        long interval = (long)(2.0 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.65f, 0.65f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            timestamp: () => ticks += interval
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        world.AdvanceFrame(Dt);
        RobotRuntime state1F = RobotVacState.GetOrCreateState(robot1F);
        RobotRuntime state2F = RobotVacState.GetOrCreateState(robot2F);

        Assert.False(RobotFloorMap.TryPickNearestDirt(robot1F, state1F, 0.08f));

        long before2F = GC.GetAllocatedBytesForCurrentThread();
        bool picked2F = RobotFloorMap.TryPickNearestDirt(robot2F, state2F, 0.08f);
        long allocated2F = GC.GetAllocatedBytesForCurrentThread() - before2F;

        Assert.False(picked2F);
        Assert.True(state2F.DeferringForDirtRoute);
        Assert.Equal(0, state2F.RouteBuffer.Capacity);
        Assert.False(RobotDirtSource.TryReadCached(dirt2F, world.FrameCount, out _));
        Assert.True(
            allocated2F < 4 * 1024,
            $"Cold 2F 169x186 robot allocated {allocated2F} bytes when remaining frame budget was zero."
        );

        // On the next frame with budget available, 2F initializes its dirt index and resumes cleanly.
        world.AdvanceFrame(Dt);
        RobotVacLifetime.KeepPassable(robot2F);
        RobotVacLifetime.TickFinalizer(robot2F);
        Assert.True(RobotDirtSource.TryReadCached(dirt2F, world.FrameCount, out _));
    }

    [Fact]
    public void NearbyClusterHopResolvesImmediatelyWithoutDeferringOrAllocatingFloorBuffer()
    {
        DirtGrid dirt = OpenDirtGrid(3.0f);
        SeedBlock(dirt, 3, 2, 0.42f);
        SeedBlock(dirt, 4, 2, 0.40f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac robot = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        long ticks = 0;
        long interval = (long)(2.0 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.65f, 0.65f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            timestamp: () => ticks += interval
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        world.AdvanceFrame(Dt);
        RobotRuntime state = RobotVacState.GetOrCreateState(robot);

        bool picked = RobotFloorMap.TryPickNearestDirt(robot, state, 0.08f);

        Assert.True(picked);
        Assert.False(state.DeferringForDirtRoute);
        Assert.Null(state.Route);
        Assert.Equal(0, state.RouteBuffer.Capacity);
        Assert.Equal(2 * dirt.BlocksW + 3, state.TargetBlockId);
        Assert.NotEmpty(robot.corners);
    }

    [Fact]
    public void LocalDirtHitAndMissChargeSharedFrameBudgetAndDenySecondRobotWhenExhausted()
    {
        DirtGrid dirt = OpenDirtGrid(3.0f);
        SeedBlock(dirt, 3, 2, 0.42f);
        SeedBlock(dirt, 10, 10, 0.45f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac first = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        RobotVac second = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        second.sys = first.sys;

        long ticks = 0;
        long interval = (long)(1.5 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            PlanSpace.ToUnity(0.65f, 0.65f, 0.101f),
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            timestamp: () => ticks += interval
        );
        using IDisposable scope = RobotWorld.UseForTest(world);
        world.AdvanceFrame(Dt);
        RobotRuntime a = RobotVacState.GetOrCreateState(first);
        RobotRuntime b = RobotVacState.GetOrCreateState(second);

        // Local hit by first robot charges 1.5 ms (> 1.35 ms budget), denying second robot on same frame.
        Assert.True(RobotFloorMap.TryPickNearestDirt(first, a, 0.08f));
        long ticksAfterFirst = ticks;
        Assert.False(RobotFloorMap.TryPickNearestDirt(second, b, 0.08f));
        Assert.Equal(ticksAfterFirst, ticks);
        Assert.True(b.DeferringForDirtRoute);
        Assert.Equal(0, b.RouteBuffer.Capacity);

        // Next frame: move start far from dirt (local miss) -> miss + Dijkstra slice shares one budget.
        world.AdvanceFrame(Dt);
        world.SetPosition(first, PlanSpace.ToUnity(0.25f, 2.50f, 0.101f));
        a.CancelRoute();
        b.CancelRoute();
        Assert.False(RobotFloorMap.TryPickNearestDirt(first, a, 0.08f));
        long ticksAfterMiss = ticks;
        Assert.False(RobotFloorMap.TryPickNearestDirt(second, b, 0.08f));
        Assert.Equal(ticksAfterMiss, ticks);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DeniedSecondRobotOn169x186GridCreatesNoRouteJobAndResolvesNearbyDirtLocallyNextFrame(
        bool firstRobotLocalHit
    )
    {
        var dirt = new DirtGrid("1F", 0f, 0f, 169 * DirtGrid.Cell, 186 * DirtGrid.Cell);
        Array.Fill(dirt.floor, true);
        SeedBlock(dirt, 3, 2, 0.42f);
        SeedBlock(dirt, 30, 30, 0.45f);
        RobotFloorGrid grid = BuildOpenFloorGrid(dirt.x0, dirt.y0, dirt.w, dirt.h);
        RobotVac first = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        RobotVac second = CreateReplayRobot(dirt, RobotVac.Mode.Cleaning, []);
        second.sys = first.sys;

        long ticks = 0;
        long interval = (long)(1.5 * Stopwatch.Frequency / 1000.0);
        Vector3 nearDirt = PlanSpace.ToUnity(0.65f, 0.65f, 0.101f);
        Vector3 farFromDirt = PlanSpace.ToUnity(7.80f, 0.65f, 0.101f);
        var world = new TestRobotWorld(
            nearDirt,
            Quaternion.identity,
            InitialClockSeconds,
            static (_, _) => true,
            grid,
            timestamp: () => ticks += interval
        );
        world.SetPosition(first, firstRobotLocalHit ? nearDirt : farFromDirt);
        using IDisposable scope = RobotWorld.UseForTest(world);
        world.AdvanceFrame(Dt);
        RobotRuntime a = RobotVacState.GetOrCreateState(first);
        RobotRuntime b = RobotVacState.GetOrCreateState(second);

        bool firstPicked = RobotFloorMap.TryPickNearestDirt(first, a, 0.08f);
        Assert.Equal(firstRobotLocalHit, firstPicked);
        long ticksAfterFirst = ticks;

        // Second robot is denied on frame 1: must NOT construct a RouteJob or read uncharged work.
        world.SetPosition(second, nearDirt);
        Assert.False(RobotFloorMap.TryPickNearestDirt(second, b, 0.08f));
        Assert.Equal(ticksAfterFirst, ticks);
        Assert.Null(b.Route);
        Assert.True(b.DeferringForDirtRoute);
        Assert.Equal(0, b.RouteBuffer.Capacity);

        // Next frame: second robot resolves nearby dirt via local fast-path with full buffer capacity still 0.
        world.AdvanceFrame(Dt);
        Assert.True(RobotFloorMap.TryPickNearestDirt(second, b, 0.08f));
        Assert.Null(b.Route);
        Assert.False(b.DeferringForDirtRoute);
        Assert.Equal(0, b.RouteBuffer.Capacity);
        Assert.NotEmpty(second.corners);
        Assert.Equal(2 * dirt.BlocksW + 3, b.TargetBlockId);
    }

    private static void AssertSecondRobotAcquiresIndependentJobOnNextFrame(
        TestRobotWorld world,
        RobotVac first,
        RobotVac second,
        RobotRoutePlanner.RouteJob firstJob,
        RobotRuntime secondState
    )
    {
        world.AdvanceFrame(Dt);
        RobotVacLifetime.KeepPassable(first);
        RobotVacLifetime.TickFinalizer(first);
        RobotVacLifetime.KeepPassable(second);
        RobotVacLifetime.TickFinalizer(second);
        if (second.corners.Count == 0)
        {
            Assert.NotNull(secondState.Route);
            Assert.NotSame(firstJob, secondState.Route);
        }
    }

    private static void ResumeBoth(TestRobotWorld world, RobotVac first, RobotVac second)
    {
        for (int i = 0; i < 200 && (first.corners.Count == 0 || second.corners.Count == 0); i++)
        {
            world.AdvanceFrame(Dt);
            RobotVacLifetime.KeepPassable(first);
            RobotVacLifetime.TickFinalizer(first);
            RobotVacLifetime.KeepPassable(second);
            RobotVacLifetime.TickFinalizer(second);
        }
    }

    private static DirtGrid OpenDirtGrid(float size)
    {
        var dirt = new DirtGrid("1F", 0, 0, size, size);
        Array.Fill(dirt.floor, true);
        return dirt;
    }
}
