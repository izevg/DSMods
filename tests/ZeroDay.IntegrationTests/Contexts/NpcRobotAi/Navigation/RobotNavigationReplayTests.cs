using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using DojinshiShop.ZeroDay.Verification;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.RobotReplayFixtures;
using Offset = System.Numerics.Vector3;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("RobotProductionReplay")]
public sealed class RobotNavigationReplayTests
{
    [Fact]
    public void GiveWayAndBlockedPrefixesUnconditionallyReturnFalse()
    {
        bool savedGiveWay = RobotVac.GiveWay;
        RobotVac.GiveWay = true;
        try
        {
            bool blockedResult = true;
            bool giveWayResult = true;

            bool runBlockedOriginal = RobotVacRoutes.Blocked(ref blockedResult);
            bool runGiveWayOriginal = RobotVacRoutes.GiveWay(ref giveWayResult);

            Assert.False(runBlockedOriginal);
            Assert.False(blockedResult);
            Assert.False(runGiveWayOriginal);
            Assert.False(giveWayResult);
        }
        finally
        {
            RobotVac.GiveWay = savedGiveWay;
        }
    }

    [Fact]
    public void TrueNoclipInvarianceProducesIdenticalTrajectoryWithPeopleStandingOnPath()
    {
        RobotFloorGrid grid = BuildOpenFloorGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 100,
            height: 100
        );
        Vector3 start = PlanSpace.ToUnity(2.0f, 2.0f, 0.101f);
        Vector3 corner1 = PlanSpace.ToUnity(2.0f, 4.0f, 0.101f);
        Vector3 goal = PlanSpace.ToUnity(3.8f, 4.0f, 0.101f);

        List<Vector3> baselineTrace = new(600);
        List<Vector3> crowdedTrace = new(600);

        ReplayResult baseline = RunNoclipReplay(
            grid,
            start,
            [corner1, goal],
            canRoll: static (_, _) => true,
            mode: RobotVac.Mode.Returning,
            peoplePresent: false,
            trace: baselineTrace
        );
        ReplayResult crowded = RunNoclipReplay(
            grid,
            start,
            [corner1, goal],
            canRoll: static (_, _) => true,
            mode: RobotVac.Mode.Returning,
            peoplePresent: true,
            trace: crowdedTrace
        );

        Assert.True(baseline.ReachedGoal, $"Baseline did not reach goal: {baseline.FinalPos}");
        Assert.True(crowded.ReachedGoal, $"Crowded did not reach goal: {crowded.FinalPos}");
        Assert.Equal(baseline.TicksUsed, crowded.TicksUsed);
        Assert.Equal(0, crowded.BlockedSkips);
        Assert.Equal(0f, crowded.GaveWaySeconds);
        Assert.Equal(baselineTrace.Count, crowdedTrace.Count);

        for (int i = 0; i < baselineTrace.Count; i++)
        {
            Assert.Equal(baselineTrace[i], crowdedTrace[i]);
        }
    }

    [Fact]
    public void PhysicallyBlockedCleaningPathSkipsPreTickTargetBlockAtExactBlockedDeadline()
    {
        Vector3 start = PlanSpace.ToUnity(2.5f, 3.2f, 0.1f);
        Vector3 goal = PlanSpace.ToUnity(2.5f, 6.0f, 0.1f);
        int expectedFirstEligibleTick =
            1 + CountTicksToReachDeadline(ContractCleaningBlockedDeadlineSeconds, Dt);

        ReplayResult result = RunPhysicalObstacleReplay(
            start: start,
            goal: goal,
            canRoll: static (_, _) => false,
            mode: RobotVac.Mode.Cleaning,
            checkBeforeTick: expectedFirstEligibleTick
        );

        int expectedTargetKey = ComputeDirtBlockKey(result.Grid, goal);
        int currentPosKey = ComputeDirtBlockKey(result.Grid, result.FinalPos);
        Assert.NotEqual(expectedTargetKey, currentPosKey);

        Assert.Equal(0, result.SkipCountBeforeDeadline);
        Assert.Equal(expectedFirstEligibleTick, result.TicksUsed);
        Assert.Single(result.SkipMap);
        Assert.True(result.SkipMap.TryGetValue(expectedTargetKey, out float expiry));
        Assert.Equal(result.ObservedTimeSeconds + 60f, expiry, precision: 3);
        Assert.Equal(1, result.BlockedSkips);
    }

    [Fact]
    public void InterruptedPhysicalBlockingResetsContinuousBlockedTimerAndSkipsAfterFreshDeadline()
    {
        Vector3 start = PlanSpace.ToUnity(2.5f, 3.2f, 0.1f);
        Vector3 goal = PlanSpace.ToUnity(2.5f, 6.0f, 0.1f);
        const int unblockTick = 62;
        int expectedFirstEligibleTick =
            unblockTick + CountTicksToReachDeadline(ContractCleaningBlockedDeadlineSeconds, Dt);

        int currentTick = 0;
        ReplayResult result = RunPhysicalObstacleReplay(
            start: start,
            goal: goal,
            canRoll: (_, _) => currentTick == unblockTick,
            mode: RobotVac.Mode.Cleaning,
            checkBeforeTick: expectedFirstEligibleTick,
            onTick: tick => currentTick = tick
        );

        int expectedTargetKey = ComputeDirtBlockKey(result.Grid, goal);
        Assert.Equal(0, result.SkipCountBeforeDeadline);
        Assert.Equal(expectedFirstEligibleTick, result.TicksUsed);
        Assert.Single(result.SkipMap);
        Assert.True(result.SkipMap.ContainsKey(expectedTargetKey));
        Assert.Equal(1, result.BlockedSkips);
    }

    [Fact]
    public void PhysicallyBlockedReturningCorridorEntersBoundedRetrySchedule()
    {
        Vector3 start = PlanSpace.ToUnity(2.5f, 3.2f, 0.1f);
        Vector3 goal = PlanSpace.ToUnity(2.5f, 6.0f, 0.1f);

        ReplayResult result = RunPhysicalObstacleReplay(
            start: start,
            goal: goal,
            canRoll: static (_, _) => false,
            mode: RobotVac.Mode.Returning
        );

        Assert.True(result.ReturnRetryPending, "Expected obstruction to schedule bounded retry.");
        Assert.Equal(0, result.RemainingCorners);
        Assert.False(result.RetryDueEarly, "Retry should not fire before cooldown.");
        Assert.True(result.RetryDueAfterWait, "Retry should become due after cooldown.");
        Assert.True(result.TicksUsed <= 280);
    }

    [Fact]
    public void Fx034SecondFloorStairLipSaveRecoversInwardAndPreservesReturningIntent()
    {
        RobotFloorGrid grid2F = BuildSecondFloorLandingGrid();
        Vector3 park2F = PlanSpace.ToUnity(2.5f, 3.0f, 3.301f);
        Vector3 exit2F = PlanSpace.ToUnity(2.5f, 3.6f, 3.301f);
        Vector3 dockDir = (exit2F - park2F).normalized;
        float dockYaw = MathF.Atan2(dockDir.x, dockDir.z);
        Quaternion dockRot = new(0f, MathF.Sin(dockYaw * 0.5f), 0f, MathF.Cos(dockYaw * 0.5f));

        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "2F", id = "fx034" };
        dock.id = "fx034";
        dock.def = new FurnitureDef { id = "robot_vacuum" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.dock = dock;
        robot.mode = RobotVac.Mode.Docked;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());

        // Exact fx034 saved pose from hshop_main.clean.json: plan (6.081664, 6.937706), y = 3.271924.
        Vector3 fx034World = PlanSpace.ToUnity(6.081664f, 6.937706f, 3.271924f);
        RobotSave? save = new()
        {
            dock = "fx034",
            state = nameof(RobotVac.Mode.Returning),
            x = fx034World.x,
            y = fx034World.y,
            z = fx034World.z,
            yaw = 180f,
        };

        var world = new TestRobotWorld(
            initialPosition: park2F,
            initialRotation: dockRot,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: grid2F,
            parkPose: park2F,
            dockRotation: dockRot,
            exitPoint: exit2F
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        bool runVanilla = RobotDockPatches.Restore(robot, ref save);

        Assert.False(runVanilla);
        Assert.NotNull(save);
        Assert.Equal(RobotVac.Mode.Returning, robot.mode);
        Assert.NotEmpty(robot.corners);

        Vector2 recoveredPlan = PlanSpace.FromUnity(world.Position);
        Assert.True(
            recoveredPlan.y <= 6.72f,
            $"fx034 recovery y={recoveredPlan.y:F4} did not project behind 6.72m stair lip."
        );
        Assert.Equal(3.301f, world.Position.y, precision: 3);
        Assert.True(grid2F.IsPointWalkable(new Planar(recoveredPlan.x, recoveredPlan.y)));
    }

    [Fact]
    public void InvalidSameFloorSaveWithNoConnectedSafeFloorFallsBackToPark()
    {
        var emptyGrid = new RobotFloorGrid(originX: 0.2f, originY: 0.2f, width: 32, height: 32);
        emptyGrid.BeginStaticBuild();
        emptyGrid.FinalizeStaticErosion();

        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "2F", id = "fx034" };
        dock.id = "fx034";
        dock.def = new FurnitureDef { id = "robot_vacuum" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.dock = dock;

        RobotSave? save = new()
        {
            dock = "fx034",
            state = nameof(RobotVac.Mode.Returning),
            x = -6.081664f,
            y = 3.271924f,
            z = -6.937706f,
            yaw = 0f,
        };

        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(2.5f, 3.0f, 3.301f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: emptyGrid,
            parkPose: PlanSpace.ToUnity(2.5f, 3.0f, 3.301f),
            dockRotation: Quaternion.identity,
            exitPoint: PlanSpace.ToUnity(2.5f, 3.6f, 3.301f)
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        bool runVanilla = RobotDockPatches.Restore(robot, ref save);

        Assert.True(runVanilla);
        Assert.Null(save);
    }

    [Fact]
    public void Fx024PickTargetSelectsNearbyStainOverDistantHeavierStain()
    {
        var grid1F = new DirtGrid("1F", 0.2f, 0.2f, 6.45f, 6.45f);
        RobotFloorGrid floorGrid = BuildOpenFloorGrid(
            originX: grid1F.x0,
            originY: grid1F.y0,
            width: grid1F.w,
            height: grid1F.h
        );
        for (int i = 0; i < grid1F.floor.Length; i++)
        {
            grid1F.floor[i] = true;
        }

        // Nearby block (13, 16) at plan (3.575, 4.325) with mean 0.153 vs distant (12, 7) with mean 0.342.
        SeedBlock(grid1F, bx: 13, by: 16, dirtValue: 0.153f);
        SeedBlock(grid1F, bx: 12, by: 7, dirtValue: 0.342f);

        CleanSystem clean = FakeUnityObject.CreateLive<CleanSystem>();
        FakeUnityObject.SetField(
            clean,
            nameof(CleanSystem.grids),
            new Dictionary<string, DirtGrid>(StringComparer.Ordinal) { ["1F"] = grid1F }
        );
        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "1F" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.sys = clean;
        robot.dock = dock;
        robot.mode = RobotVac.Mode.Cleaning;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());
        FakeUnityObject.SetField(robot, nameof(RobotVac.skip), new Dictionary<int, float>());

        Vector3 fx024Pos = PlanSpace.ToUnity(3.696414f, 4.544026f, 0.101f);
        var world = new TestRobotWorld(
            initialPosition: fx024Pos,
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid
        );

        bool picked = false;
        using (RobotWorld.UseForTest(world))
        {
            bool runVanilla = RobotVacRoutes.PickTarget(robot, 0.08f, ref picked);
            Assert.False(runVanilla);
        }

        Assert.True(picked);
        Assert.NotEmpty(robot.corners);
        int nearbyBlock = 16 * grid1F.BlocksW + 13;
        Assert.True(RobotVacState.TryGetState(robot, out RobotRuntime state));
        Assert.Equal(nearbyBlock, state.TargetBlockId);
        Vector2 standPlan = PlanSpace.FromUnity(robot.target);
        Vector2 nearbyCentre = new(3.575f, 4.325f);
        Assert.True(Vector2.Distance(standPlan, nearbyCentre) < 0.40f);
    }

    [Fact]
    public void B2ErodedMarginReturningRobotEscapesMonotonicallyViaFiveMillimeterSubstepsAndDocks()
    {
        // Reproduces Astra B2 coordinates on 1F origin (0.2, 0.2): start=(-0.7938, 0.1010, -8.9188) -> plan (0.7938, 8.9188).
        RobotFloorGrid floorGrid = BuildOpenFloorGrid(
            originX: 0.2f,
            originY: 0.2f,
            width: 120,
            height: 180
        );
        // Place fixture near edge at plan x = 0.7938 + 0.175 = 0.9688 so start cell centre (0.79375) is 17.5cm from fixture (eroded by 18cm).
        // First safe cell lies inward at plan x = 0.73125 -> Unity (-0.7313, 0.1010, -8.9188).
        floorGrid.MarkObstacleRect(0.9688f, 8.40f, 1.40f, 9.40f);

        Vector3 start = new(-0.7938f, 0.1010f, -8.9188f);
        Vector2 startPlan = PlanSpace.FromUnity(start);
        Assert.False(floorGrid.IsPointWalkable(new Planar(startPlan.x, startPlan.y)));

        Vector3 park = PlanSpace.ToUnity(0.50f, 7.60f, 0.1010f);
        Vector3 exit = PlanSpace.ToUnity(0.50f, 8.20f, 0.1010f);
        Vector3 dockDir = (exit - park).normalized;
        float dockYaw = MathF.Atan2(dockDir.x, dockDir.z);
        Quaternion dockRot = new(0f, MathF.Sin(dockYaw * 0.5f), 0f, MathF.Cos(dockYaw * 0.5f));

        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "1F" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.dock = dock;
        robot.mode = RobotVac.Mode.Returning;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());

        var runtime = new RobotRuntime(collider: null);
        var world = new TestRobotWorld(
            initialPosition: start,
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid,
            parkPose: park,
            dockRotation: dockRot,
            exitPoint: exit,
            enforceGridEscapeInCanRoll: true,
            realDockLaneCheck: true
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        RobotReturn.Repath(robot, runtime);

        Assert.True(runtime.JoiningFloorGrid);
        Assert.NotEmpty(robot.corners);
        Vector3 firstCorner = robot.corners[0];
        Assert.Equal(-0.7313f, firstCorner.x, precision: 3);
        Assert.Equal(-8.9188f, firstCorner.z, precision: 3);

        bool reachedExit = false;
        for (int tick = 0; tick < 600; tick++)
        {
            world.AdvanceFrame(Dt);
            if (RobotDrive.Advance(robot, runtime, Dt, reverse: false))
            {
                reachedExit = true;
                break;
            }
        }

        Assert.True(reachedExit, $"Robot stalled at {world.Position} instead of escaping margin.");
        Assert.False(runtime.JoiningFloorGrid);
        Assert.False(runtime.Progress.IsReturnRecoveryExhausted);
    }

    [Fact]
    public void B2PhysicallyBoxedInReturningRobotExhaustsRecoveryAndPreservesPriorClearRetreat()
    {
        RobotFloorGrid floorGrid = BuildOpenFloorGrid(
            originX: 0f,
            originY: 0f,
            width: 80,
            height: 80
        );
        Vector3 priorClear = PlanSpace.ToUnity(1.80f, 2.00f, 0.101f);
        Vector3 currentPos = PlanSpace.ToUnity(2.12f, 2.00f, 0.101f);
        Vector3 park = PlanSpace.ToUnity(2.00f, 4.00f, 0.101f);
        Vector3 exit = PlanSpace.ToUnity(2.00f, 3.40f, 0.101f);
        Vector3 dockDir = (exit - park).normalized;
        float dockYaw = MathF.Atan2(dockDir.x, dockDir.z);
        Quaternion dockRot = new(0f, MathF.Sin(dockYaw * 0.5f), 0f, MathF.Cos(dockYaw * 0.5f));

        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "1F" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.dock = dock;
        robot.mode = RobotVac.Mode.Returning;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());

        var runtime = new RobotRuntime(collider: null);
        runtime.RecordSafePosition(priorClear);
        runtime.RecordSafePosition(currentPos);

        // Stamp obstacle right over currentPos so only priorClear remains walkable.
        floorGrid.MarkObstacleRect(2.12f, 1.90f, 2.40f, 2.10f);

        var world = new TestRobotWorld(
            initialPosition: currentPos,
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => false,
            injectedGrid: floorGrid,
            parkPose: park,
            dockRotation: dockRot,
            exitPoint: exit,
            realDockLaneCheck: true
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        Assert.True(runtime.TryGetRetreatPosition(robot, currentPos, out Vector3 retreat));
        Assert.Equal(priorClear, retreat);

        // Three failed return attempts while physically boxed in must exhaust recovery.
        RobotReturn.Repath(robot, runtime);
        RobotReturn.Repath(robot, runtime);
        RobotReturn.Repath(robot, runtime);

        Assert.True(runtime.Progress.IsReturnRecoveryExhausted);
        Assert.True(runtime.ReturnPath.Pending);
        Assert.False(runtime.ReturnPath.IsDue(world.TimeSeconds + 2.0f));
        Assert.True(runtime.ReturnPath.IsDue(world.TimeSeconds + 5.1f));
    }

    [Fact]
    public void M6FailedCrossBoundaryApproachSkipsOnlySourceBlockNotAdjacentStandBlock()
    {
        var grid1F = new DirtGrid("1F", 0f, 0f, 4.0f, 4.0f);
        RobotFloorGrid floorGrid = BuildOpenFloorGrid(
            originX: grid1F.x0,
            originY: grid1F.y0,
            width: grid1F.w,
            height: grid1F.h
        );
        for (int i = 0; i < grid1F.floor.Length; i++)
        {
            grid1F.floor[i] = true;
        }

        // Seed edge cells of block (4, 5) so closest stand cell lies inside adjacent block (4, 4).
        int sourceBx = 4;
        int sourceBy = 5;
        int sourceBlock = sourceBy * grid1F.BlocksW + sourceBx;
        int adjacentBlock = (sourceBy - 1) * grid1F.BlocksW + sourceBx;
        grid1F.Set(sourceBx * 4 + 1, sourceBy * 4, 0.80f);
        grid1F.Set(sourceBx * 4 + 2, sourceBy * 4, 0.80f);

        RobotVac robot = CreateReplayRobot(grid1F, RobotVac.Mode.Cleaning, []);

        Vector3 start = PlanSpace.ToUnity(
            grid1F.CentreX(sourceBx * 4 + 1),
            grid1F.CentreY(sourceBy * 4 - 4),
            0.101f
        );
        var world = new TestRobotWorld(
            initialPosition: start,
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => false,
            injectedGrid: floorGrid
        );

        using IDisposable _ = RobotWorld.UseForTest(world);

        bool picked = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref picked);
        Assert.True(picked);
        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
        Assert.Equal(sourceBlock, runtime.TargetBlockId);
        Assert.Equal(adjacentBlock, ComputeDirtBlockKey(grid1F, robot.target));

        // Drive until blocked deadline fires (allowing time for any initial yaw turn).
        for (int tick = 0; tick < 240; tick++)
        {
            world.AdvanceFrame(Dt);
            if (RobotDrive.Advance(robot, runtime, Dt, reverse: false))
            {
                break;
            }
        }

        Assert.Equal(1, robot.blockedSkips);
        Assert.True(robot.skip.ContainsKey(sourceBlock));
        Assert.False(robot.skip.ContainsKey(adjacentBlock));

        // Fresh dirt in adjacentBlock must be immediately selectable!
        SeedBlock(grid1F, sourceBx, sourceBy - 1, dirtValue: 0.40f);
        bool pickedAdjacent = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedAdjacent);
        Assert.True(pickedAdjacent);
        Assert.Equal(adjacentBlock, runtime.TargetBlockId);
    }

    [Fact]
    public void LiveDriveSkipAssertionEnforcesExactSingleDeltaAndOneMillisecondPrecision()
    {
        var grid = new DirtGrid("1F", 0f, 0f, 6.4f, 11.8f);
        Vector3 start = PlanSpace.ToUnity(2.5f, 3.2f, 0.1f);
        Vector3 goal = PlanSpace.ToUnity(2.5f, 6.0f, 0.1f);
        int targetKey = ComputeDirtBlockKey(grid, goal);
        int currentPosKey = ComputeDirtBlockKey(grid, start);
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        var posOffset = new Offset(start.x, start.y, start.z);
        var goalOffset = new Offset(goal.x, goal.y, goal.z);

        RobotDrive.SkipObservation Observe(int count, int key, float expiry) =>
            new(
                robot,
                posOffset,
                goalOffset,
                timeSeconds: 100f,
                blockedSkip: true,
                deltaCount: count,
                addedKey: key,
                addedExpiry: expiry
            );

        var exact = Observe(1, targetKey, 160.0005f);
        RobotRegressionChecks.AssertDriveSkipObservation(
            grid,
            [exact],
            targetKey,
            expectBlockedSkip: true,
            "exact"
        );

        var lateExpiry = Observe(1, targetKey, 160.05f);
        Assert.Throws<InvalidOperationException>(() =>
            RobotRegressionChecks.AssertDriveSkipObservation(
                grid,
                [lateExpiry],
                targetKey,
                expectBlockedSkip: true,
                "late-50ms"
            )
        );

        var twoEntries = Observe(2, targetKey, 160f);
        Assert.Throws<InvalidOperationException>(() =>
            RobotRegressionChecks.AssertDriveSkipObservation(
                grid,
                [twoEntries],
                targetKey,
                expectBlockedSkip: true,
                "two-entries"
            )
        );

        var wrongPosKey = Observe(1, currentPosKey, 160f);
        Assert.Throws<InvalidOperationException>(() =>
            RobotRegressionChecks.AssertDriveSkipObservation(
                grid,
                [wrongPosKey],
                targetKey,
                expectBlockedSkip: true,
                "pos-key"
            )
        );
    }

    [Fact]
    public void WarmedRobotDriveAdvanceAllocatesZeroBytes()
    {
        Vector3 start = PlanSpace.ToUnity(2.5f, 3.2f, 0.101f);
        Vector3 goal = PlanSpace.ToUnity(2.5f, 6.0f, 0.101f);
        Vector3 forward = (goal - start).normalized;
        float yaw = MathF.Atan2(forward.x, forward.z);
        Quaternion rot = new(0f, MathF.Sin(yaw * 0.5f), 0f, MathF.Cos(yaw * 0.5f));

        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.mode = RobotVac.Mode.Returning;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3> { goal });
        robot.corner = 0;

        var world = new TestRobotWorld(start, rot, InitialClockSeconds, static (_, _) => true);
        var state = new RobotRuntime(collider: null);

        using IDisposable _ = RobotWorld.UseForTest(world);
        for (int i = 0; i < 10_000; i++)
        {
            world.SetPosition(robot, start);
            robot.corner = 0;
            RobotDrive.Advance(robot, state, Dt, reverse: false);
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10_000; i++)
        {
            world.SetPosition(robot, start);
            robot.corner = 0;
            RobotDrive.Advance(robot, state, Dt, reverse: false);
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, allocated);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData("", true)]
    [InlineData("CustomMode", false)]
    [InlineData("Leaving", true)]
    [InlineData("Cleaning", true)]
    [InlineData("Returning", true)]
    [InlineData("Docked", false)]
    [InlineData("Docking", false)]
    public void PatchedRestoreRecoversOnlyKnownCrossFloorMovingStates(
        string? savedState,
        bool expectCleared
    )
    {
        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = "2F", id = "fx034" };
        dock.id = "fx034";
        dock.def = new FurnitureDef { id = "robot_vacuum" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.dock = dock;

        RobotSave original = new()
        {
            dock = "fx034",
            state = savedState,
            x = 1.0f,
            y = 0.1f,
            z = 2.0f,
            yaw = 0f,
        };
        RobotSave? save = original;

        bool runVanilla = RobotDockPatches.Restore(robot, ref save);

        Assert.True(runVanilla);
        if (expectCleared)
        {
            Assert.Null(save);
        }
        else
        {
            Assert.Same(original, save);
            Assert.Equal(savedState, original.state);
        }
    }

    [Fact]
    public void PlaceRuleAndMoveFixtureShortCircuitNonDockFixturesWithoutBlocking()
    {
        CleanSystem clean = FakeUnityObject.CreateLive<CleanSystem>();
        // Leave clean.robots null so eager evaluation of HasActiveRobot on a non-dock
        // would throw when accessing clean.robots.Count.
        DepthFixture shelf = FakeUnityObject.CreateLive<DepthFixture>();
        shelf.def = new FurnitureDef { id = "shelf_manga" };
        PlacementResult? placeResult = null;
        string? moveResult = null;

        bool allowPlace = RobotDockPatches.PlaceRule(clean, shelf.def, shelf, ref placeResult);
        bool allowMove = RobotDockPatches.MoveFixture(shelf, ref moveResult);

        Assert.True(allowPlace);
        Assert.Null(placeResult);
        Assert.True(allowMove);
        Assert.Null(moveResult);
    }

    [Fact]
    public void PlacementPreviewInvalidatesCacheOnBothRobotHomeTransitions()
    {
        CleanSystem? previousClean = CleanSystem.Instance;
        CleanSystem clean = FakeUnityObject.CreateLive<CleanSystem>();
        FakeUnityObject.SetField(clean, nameof(CleanSystem.robots), new List<RobotVac>());
        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.def = new FurnitureDef { id = "robot_vacuum" };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.dock = dock;
        robot.mode = RobotVac.Mode.Cleaning;
        clean.robots.Add(robot);

        PlacementController controller = new(null!);
        controller.moving = dock;
        controller.def = dock.def;

        SetCleanSystemInstance(clean);
        try
        {
            controller.checkedKey = "cached-pose-key";
            RobotDockPatches.BeforeSetPose(controller);
            Assert.Null(controller.checkedKey);

            controller.checkedKey = "cached-pose-key";
            RobotDockPatches.BeforeSetPose(controller);
            Assert.Equal("cached-pose-key", controller.checkedKey);

            robot.mode = RobotVac.Mode.Docked;
            RobotDockPatches.BeforeSetPose(controller);
            Assert.Null(controller.checkedKey);

            controller.checkedKey = "cached-pose-key";
            robot.mode = RobotVac.Mode.Leaving;
            RobotDockPatches.BeforeSetPose(controller);
            Assert.Null(controller.checkedKey);
        }
        finally
        {
            SetCleanSystemInstance(previousClean);
        }
    }

    private const float ContractCleaningBlockedDeadlineSeconds = 1.5f;

    private static RobotFloorGrid BuildSecondFloorLandingGrid()
    {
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

    private static int CountTicksToReachDeadline(float deadlineSeconds, float dt)
    {
        float accumulated = 0f;
        int ticks = 0;
        while (accumulated < deadlineSeconds)
        {
            accumulated += dt;
            ticks++;
        }

        return ticks;
    }

    private static int ComputeDirtBlockKey(DirtGrid grid, Vector3 unityPosition)
    {
        Vector2 plan = PlanSpace.FromUnity(unityPosition);
        Assert.True(
            grid.CellOf(plan.x, plan.y, out int cx, out int cy),
            $"Position {unityPosition} (plan {plan}) lies outside 1F DirtGrid."
        );
        return cy / DirtGrid.Block * grid.BlocksW + cx / DirtGrid.Block;
    }

    private static void SetCleanSystemInstance(CleanSystem? value)
    {
        PropertyInfo prop =
            typeof(CleanSystem).GetProperty(
                nameof(CleanSystem.Instance),
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic
            )
            ?? throw new MissingMemberException(nameof(CleanSystem), nameof(CleanSystem.Instance));
        prop.SetValue(null, value);
    }

    private static ReplayResult RunNoclipReplay(
        RobotFloorGrid floorGrid,
        Vector3 start,
        List<Vector3> corners,
        Func<Vector3, Vector3, bool> canRoll,
        RobotVac.Mode mode,
        bool peoplePresent,
        List<Vector3> trace
    )
    {
        var grid1F = new DirtGrid("1F", 0.2f, 0.2f, 6.45f, 6.45f);
        RobotVac robot = CreateReplayRobot(grid1F, mode, corners);
        robot.corner = 0;
        robot.target = corners[corners.Count - 1];

        var runtime = new RobotRuntime(collider: null);
        Vector3 initialForward = (corners[0] - start).normalized;
        float yaw = MathF.Atan2(initialForward.x, initialForward.z);
        Quaternion initialRot = new(0f, MathF.Sin(yaw * 0.5f), 0f, MathF.Cos(yaw * 0.5f));
        var world = new TestRobotWorld(
            initialPosition: start,
            initialRotation: initialRot,
            initialTime: InitialClockSeconds,
            canRoll: canRoll,
            injectedGrid: floorGrid
        );

        bool savedGiveWay = RobotVac.GiveWay;
        RobotVac.GiveWay = true;
        try
        {
            using IDisposable _ = RobotWorld.UseForTest(world);
            const int maxTicks = 1200;
            int tick = 0;
            bool finished = false;
            while (tick < maxTicks && !finished)
            {
                tick++;
                world.AdvanceFrame(Dt);
                if (peoplePresent)
                {
                    // Simulate player/NPC standing directly on top of robot & waypoints while GiveWay/Blocked execute.
                    bool gw = true;
                    RobotVacRoutes.GiveWay(ref gw);
                    Assert.False(gw);
                }

                finished = RobotDrive.Advance(robot, runtime, Dt, reverse: false);
                trace.Add(world.Position);
            }

            return new ReplayResult(
                world.Position,
                tick,
                world.TimeSeconds,
                grid1F,
                ReachedGoal: finished,
                BlockedSkips: robot.blockedSkips,
                GaveWaySeconds: robot.gaveWay,
                SkipCountBeforeDeadline: 0,
                SkipMap: new Dictionary<int, float>(robot.skip),
                ReturnRetryPending: runtime.ReturnPath.Pending,
                RemainingCorners: robot.corners.Count,
                RetryDueEarly: false,
                RetryDueAfterWait: false
            );
        }
        finally
        {
            RobotVac.GiveWay = savedGiveWay;
        }
    }

    private static ReplayResult RunPhysicalObstacleReplay(
        Vector3 start,
        Vector3 goal,
        Func<Vector3, Vector3, bool> canRoll,
        RobotVac.Mode mode,
        int checkBeforeTick = 0,
        Action<int>? onTick = null
    )
    {
        var grid1F = new DirtGrid("1F", 0f, 0f, 6.4f, 11.8f);
        RobotVac robot = CreateReplayRobot(grid1F, mode, [goal]);
        robot.corner = 0;
        robot.target = goal;

        var runtime = new RobotRuntime(collider: null);
        Vector3 initialForward = (goal - start).normalized;
        float yaw = MathF.Atan2(initialForward.x, initialForward.z);
        Quaternion initialRot = new(0f, MathF.Sin(yaw * 0.5f), 0f, MathF.Cos(yaw * 0.5f));
        var world = new TestRobotWorld(
            initialPosition: start,
            initialRotation: initialRot,
            initialTime: InitialClockSeconds,
            canRoll: canRoll
        );

        using IDisposable _ = RobotWorld.UseForTest(world);

        int skipCountBeforeDeadline = 0;
        for (int tick = 1; tick <= 1200; tick++)
        {
            onTick?.Invoke(tick);
            world.AdvanceFrame(Dt);
            bool finished = RobotDrive.Advance(robot, runtime, Dt, reverse: false);

            if (checkBeforeTick > 0 && tick < checkBeforeTick)
            {
                skipCountBeforeDeadline = Math.Max(skipCountBeforeDeadline, robot.skip.Count);
            }

            bool skipped = robot.skip.Count > 0;
            bool reached =
                finished
                && !skipped
                && Planar.Distance(
                    new Planar(world.Position.x, world.Position.z),
                    new Planar(goal.x, goal.z)
                )
                    < RobotAvoidance.FinalCornerReach + 0.05f;
            if (reached || skipped || runtime.ReturnPath.Pending)
            {
                return new ReplayResult(
                    world.Position,
                    tick,
                    world.TimeSeconds,
                    grid1F,
                    ReachedGoal: reached,
                    BlockedSkips: robot.blockedSkips,
                    GaveWaySeconds: robot.gaveWay,
                    SkipCountBeforeDeadline: skipCountBeforeDeadline,
                    SkipMap: new Dictionary<int, float>(robot.skip),
                    ReturnRetryPending: runtime.ReturnPath.Pending,
                    RemainingCorners: robot.corners.Count,
                    RetryDueEarly: runtime.ReturnPath.IsDue(world.TimeSeconds + 0.5f),
                    RetryDueAfterWait: runtime.ReturnPath.IsDue(world.TimeSeconds + 1.6f)
                );
            }
        }

        return new ReplayResult(
            world.Position,
            1200,
            world.TimeSeconds,
            grid1F,
            ReachedGoal: false,
            BlockedSkips: robot.blockedSkips,
            GaveWaySeconds: robot.gaveWay,
            SkipCountBeforeDeadline: skipCountBeforeDeadline,
            SkipMap: new Dictionary<int, float>(robot.skip),
            ReturnRetryPending: runtime.ReturnPath.Pending,
            RemainingCorners: robot.corners.Count,
            RetryDueEarly: false,
            RetryDueAfterWait: false
        );
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct ReplayResult(
        Vector3 FinalPos,
        int TicksUsed,
        float ObservedTimeSeconds,
        DirtGrid Grid,
        bool ReachedGoal,
        int BlockedSkips,
        float GaveWaySeconds,
        int SkipCountBeforeDeadline,
        Dictionary<int, float> SkipMap,
        bool ReturnRetryPending,
        int RemainingCorners,
        bool RetryDueEarly,
        bool RetryDueAfterWait
    );
}

[CollectionDefinition("RobotProductionReplay", DisableParallelization = true)]
public sealed class RobotProductionReplaySuite : ICollectionFixture<UnityRuntimeFixture>;
