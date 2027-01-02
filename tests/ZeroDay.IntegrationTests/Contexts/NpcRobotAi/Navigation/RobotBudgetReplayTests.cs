using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using DojinshiShop.ModsBase.Domain.Scheduling;
using DojinshiShop.ModsBase.Runtime.Resources.Scopes;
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
public sealed class RobotBudgetReplayTests
{
    [Fact]
    public void M8PendingFloorBuildDefersCleaningWithoutGoingHomeAndResumesOnPublish()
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

        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.40f);
        int dirtyBlock = 6 * grid1F.BlocksW + 6;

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

        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(1.0f, 1.0f, 0.101f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid,
            buildPending: true
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        bool pickedWhilePending = false;
        // Simulate vanilla RobotVac.Tick calling PickTarget and immediately falling back to GoHome.
        RobotVacLifetime.KeepPassable(robot);
        try
        {
            RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedWhilePending);
            Assert.False(pickedWhilePending);
            RobotVacRoutes.GoHome(robot);
        }
        finally
        {
            RobotVacLifetime.TickFinalizer(robot);
        }

        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);

        Assert.Equal(RobotVac.Mode.Cleaning, robot.mode);
        Assert.True(runtime.DeferringForFloorBuild);
        Assert.Equal(0, robot.blockedSkips);

        // Drive while pending must wait cleanly without completing or skipping.
        Assert.False(RobotDrive.Advance(robot, runtime, Dt, reverse: false));

        // Publish completed grid and tick KeepPassable: must immediately resume cleaning dirtyBlock.
        world.BuildPending = false;
        RobotVacLifetime.KeepPassable(robot);
        RobotVacLifetime.TickFinalizer(robot);

        Assert.False(runtime.DeferringForFloorBuild);
        Assert.Equal(RobotVac.Mode.Cleaning, robot.mode);
        Assert.Equal(dirtyBlock, runtime.TargetBlockId);
        Assert.NotEmpty(robot.corners);
    }

    [Fact]
    public void R2_3ManualToggleWhileDockedDuringFloorBuildReplaysStartOnPublishAboveManualThreshold()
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

        int dirtyBlock = 6 * grid1F.BlocksW + 6;
        // 0.14 is below the 0.18 auto-start gate and above the 0.08 manual threshold.
        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.14f);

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
        robot.mode = RobotVac.Mode.Docked;
        robot.charge = 5f;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());
        FakeUnityObject.SetField(robot, nameof(RobotVac.skip), new Dictionary<int, float>());

        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(1.0f, 1.0f, 0.101f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid,
            buildPending: true
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        string? toggleResult = "Nothing to clean on this floor";
        bool pickedDuringToggle = false;
        RobotVacLifetime.TogglePrefix(robot);
        try
        {
            RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedDuringToggle);
            RobotVacLifetime.TogglePostfix(robot, ref toggleResult);
        }
        finally
        {
            RobotVacLifetime.ToggleFinalizer(robot);
        }

        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
        Assert.False(pickedDuringToggle);
        Assert.Null(toggleResult);
        Assert.True(runtime.ManualStartPending);
        Assert.True(runtime.DeferringForFloorBuild);

        // Publish completed grid and tick KeepPassable: robot must leave dock automatically.
        world.BuildPending = false;
        RobotVacLifetime.KeepPassable(robot);
        RobotVacLifetime.TickFinalizer(robot);

        Assert.False(runtime.ManualStartPending);
        Assert.False(runtime.DeferringForFloorBuild);
        Assert.Equal(RobotVac.Mode.Leaving, robot.mode);
        Assert.Equal(20f, robot.charge);
        Assert.Equal(dirtyBlock, runtime.TargetBlockId);
        Assert.NotEmpty(robot.corners);
    }

    [Fact]
    public void ModuleTeardownClearsStaleManualStartPendingSoLowChargeRobotStaysDockedAfterReactivation()
    {
        var grid1F = new DirtGrid("1F", 0f, 0f, 4.0f, 4.0f);
        RobotFloorGrid floorGrid = BuildOpenFloorGrid(
            originX: grid1F.x0,
            originY: grid1F.y0,
            width: grid1F.w,
            height: grid1F.h
        );
        Array.Fill(grid1F.floor, true);
        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.14f);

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
        robot.mode = RobotVac.Mode.Docked;
        robot.charge = 5f;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());
        FakeUnityObject.SetField(robot, nameof(RobotVac.skip), new Dictionary<int, float>());

        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(1.0f, 1.0f, 0.101f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid,
            buildPending: true
        );

        var module = new NpcRobotAiModule();
        using IDisposable worldScope = RobotWorld.UseForTest(world);
        using (var firstActivation = new TeardownScope())
        {
            module.Activate(firstActivation);
            string? toggleResult = "Nothing to clean on this floor";
            bool pickedDuringToggle = false;
            RobotVacLifetime.TogglePrefix(robot);
            try
            {
                RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedDuringToggle);
                RobotVacLifetime.TogglePostfix(robot, ref toggleResult);
            }
            finally
            {
                RobotVacLifetime.ToggleFinalizer(robot);
            }

            RobotRuntime beforeTeardown = RobotVacState.GetOrCreateState(robot);
            Assert.True(beforeTeardown.ManualStartPending);
            Assert.True(beforeTeardown.DeferringForFloorBuild);
        }

        using (var secondActivation = new TeardownScope())
        {
            module.Activate(secondActivation);
            world.BuildPending = false;
            RobotVacLifetime.KeepPassable(robot);
            RobotVacLifetime.TickFinalizer(robot);

            Assert.Equal(RobotVac.Mode.Docked, robot.mode);
            Assert.Equal(5f, robot.charge);
            Assert.Empty(robot.corners);
            Assert.False(RobotVacState.GetOrCreateState(robot).ManualStartPending);
        }
    }

    [Fact]
    public void ModuleReactivationDuringPendingReturningWithEmptyCornersOutsideDockRepathsInsteadOfArriving()
    {
        DirtGrid grid1F = CreateOpenDirtGrid("1F", 0f, 0f, 3.5f, 3.5f);
        RobotFloorGrid floorGrid = BuildOpenFloorGrid(
            originX: grid1F.x0,
            originY: grid1F.y0,
            width: grid1F.w,
            height: grid1F.h
        );
        RobotVac robot = CreateReplayRobot(grid1F, RobotVac.Mode.Cleaning, []);
        long ticks = 0;
        long interval = (long)(0.8 * Stopwatch.Frequency / 1000.0);
        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(0.50f, 0.50f, 0.101f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid,
            parkPose: PlanSpace.ToUnity(3.00f, 3.00f, 0.101f),
            dockRotation: Quaternion.identity,
            realDockLaneCheck: true,
            timestamp: () => ticks += interval
        );

        var module = new NpcRobotAiModule();
        using IDisposable worldScope = RobotWorld.UseForTest(world);
        using (var firstActivation = new TeardownScope())
        {
            module.Activate(firstActivation);
            world.AdvanceFrame(Dt);
            RobotVacRoutes.GoHome(robot);
            RobotRuntime beforeTeardown = RobotVacState.GetOrCreateState(robot);
            Assert.Equal(RobotVac.Mode.Returning, robot.mode);
            Assert.True(beforeTeardown.ReturnPath.Pending);
            Assert.Empty(robot.corners);
        }

        // After module teardown + re-activation, robot is still Mode.Returning with empty corners outside dock.
        using (var secondActivation = new TeardownScope())
        {
            module.Activate(secondActivation);
            world.AdvanceFrame(Dt);
            RobotVacLifetime.KeepPassable(robot);
            bool arrived = true;
            RobotVacRoutes.Drive(robot, Dt, reverse: false, ref arrived);
            RobotVacLifetime.TickFinalizer(robot);

            Assert.False(arrived);
            Assert.Equal(RobotVac.Mode.Returning, robot.mode);
            Assert.True(RobotVacState.GetOrCreateState(robot).ReturnPath.Pending);

            for (int frame = 0; frame < 60 && robot.corners.Count == 0; frame++)
            {
                world.AdvanceFrame(Dt);
                RobotVacLifetime.KeepPassable(robot);
                RobotVacLifetime.TickFinalizer(robot);
            }

            Assert.Equal(RobotVac.Mode.Returning, robot.mode);
            Assert.NotEmpty(robot.corners);
        }
    }

    [Fact]
    public void R2_3ManualToggleReturnDuringPendingBuildTransitionsToReturningAndNeverResumesCleaning()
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

        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.40f);

        RobotVac robot = CreateReplayRobot(grid1F, RobotVac.Mode.Cleaning, []);

        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(2.5f, 2.5f, 0.101f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid,
            parkPose: PlanSpace.ToUnity(1.0f, 1.0f, 0.101f),
            buildPending: true
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        // Enter deferred cleaning pick from Tick first.
        bool pickedWhilePending = false;
        RobotVacLifetime.KeepPassable(robot);
        try
        {
            RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedWhilePending);
            RobotVacRoutes.GoHome(robot);
        }
        finally
        {
            RobotVacLifetime.TickFinalizer(robot);
        }

        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
        Assert.Equal(RobotVac.Mode.Cleaning, robot.mode);
        Assert.True(runtime.DeferringForFloorBuild);

        // Player presses E (Toggle -> GoHome outside Tick): must NOT be swallowed.
        RobotVacLifetime.TogglePrefix(robot);
        try
        {
            RobotVacRoutes.GoHome(robot);
        }
        finally
        {
            RobotVacLifetime.ToggleFinalizer(robot);
        }

        Assert.Equal(RobotVac.Mode.Returning, robot.mode);
        Assert.False(runtime.DeferringForFloorBuild);
        Assert.True(runtime.ReturnPath.Pending);

        // Publish completed grid and tick KeepPassable: must plan return path, NOT resume cleaning.
        world.BuildPending = false;
        RobotVacLifetime.KeepPassable(robot);
        RobotVacLifetime.TickFinalizer(robot);

        Assert.Equal(RobotVac.Mode.Returning, robot.mode);
        Assert.False(runtime.ReturnPath.Pending);
        Assert.NotEmpty(robot.corners);
    }

    [Fact]
    public void R3_1SharedFrameBudgetCapsCombinedTwoFloorWorkWithinSingleFrameBudget()
    {
        var budget = new CooperativeFrameBudget(RobotFloorStaticBuilder.DefaultFrameBudgetMs);

        TwoFloorBudgetReplayResult result = RunTwoFloorBudgetSimulation(
            budget,
            work1FMs: 8.10,
            work2FMs: 8.10
        );

        Assert.True(result.BothPublished);
        Assert.True(
            result.MaxCombinedFrameMs <= RobotFloorStaticBuilder.DefaultFrameBudgetMs + 1e-6
        );
        Assert.Equal(0, result.FramesExceedingSingleBudget);
    }

    [Fact]
    public void R3_1SharedFrameBudgetAlternatesFairlyWithoutStarvingSecondFloor()
    {
        var budget = new CooperativeFrameBudget(RobotFloorStaticBuilder.DefaultFrameBudgetMs);

        TwoFloorBudgetReplayResult result = RunTwoFloorBudgetSimulation(
            budget,
            work1FMs: 6.75,
            work2FMs: 6.75
        );

        Assert.True(result.BothPublished);
        Assert.Equal(
            new[] { "2F", "1F", "2F", "1F", "2F", "1F", "2F", "1F", "2F", "1F" },
            result.ServedOrder
        );
    }

    [Fact]
    public void R3_1SharedFrameBudgetReusesRemainingTimeAfterEarlyFinishAndRespectsOverlayReserve()
    {
        var budget = new CooperativeFrameBudget(RobotFloorStaticBuilder.DefaultFrameBudgetMs);

        bool firstAcquired = budget.TryAcquire(
            frame: 10,
            level: "2F",
            RobotFloorStaticBuilder.DynamicOverlayReserveMs,
            out double firstBudgetMs
        );
        budget.RecordElapsed(0.25);
        budget.ClearLevel("2F");
        bool secondAcquired = budget.TryAcquire(
            frame: 10,
            level: "1F",
            RobotFloorStaticBuilder.MinSliceBudgetMs,
            out double secondBudgetMs
        );
        budget.RecordElapsed(0.75);
        bool thirdOverlayAcquired = budget.TryAcquire(
            frame: 10,
            level: "3F",
            RobotFloorStaticBuilder.DynamicOverlayReserveMs,
            out double thirdBudgetMs
        );

        Assert.True(firstAcquired);
        Assert.Equal(RobotFloorStaticBuilder.DefaultFrameBudgetMs, firstBudgetMs, precision: 6);
        Assert.True(secondAcquired);
        Assert.Equal(1.10, secondBudgetMs, precision: 6);
        Assert.False(thirdOverlayAcquired);
        Assert.Equal(0.0, thirdBudgetMs, precision: 6);
    }

    [Fact]
    public void R3_1SharedFrameBudgetRecoversImmediatelyWhenDeferredPeerStopsTicking()
    {
        var budget = new CooperativeFrameBudget(RobotFloorStaticBuilder.DefaultFrameBudgetMs);

        bool frame1Floor2 = budget.TryAcquire(
            frame: 1,
            level: "2F",
            RobotFloorStaticBuilder.MinSliceBudgetMs,
            out _
        );
        budget.RecordElapsed(RobotFloorStaticBuilder.DefaultFrameBudgetMs);
        bool frame1Floor1Deferred = budget.TryAcquire(
            frame: 1,
            level: "1F",
            RobotFloorStaticBuilder.MinSliceBudgetMs,
            out _
        );
        bool frame2Floor2Yielded = budget.TryAcquire(
            frame: 2,
            level: "2F",
            RobotFloorStaticBuilder.MinSliceBudgetMs,
            out _
        );
        // 1F never ticks on frame 2; on frame 3 and 4, 2F must resume without stalling.
        bool frame3Floor2Resumed = budget.TryAcquire(
            frame: 3,
            level: "2F",
            RobotFloorStaticBuilder.MinSliceBudgetMs,
            out double frame3BudgetMs
        );
        budget.RecordElapsed(RobotFloorStaticBuilder.DefaultFrameBudgetMs);
        bool frame4Floor2Continuous = budget.TryAcquire(
            frame: 4,
            level: "2F",
            RobotFloorStaticBuilder.MinSliceBudgetMs,
            out double frame4BudgetMs
        );

        Assert.True(frame1Floor2);
        Assert.False(frame1Floor1Deferred);
        Assert.False(frame2Floor2Yielded);
        Assert.True(frame3Floor2Resumed);
        Assert.Equal(RobotFloorStaticBuilder.DefaultFrameBudgetMs, frame3BudgetMs, precision: 6);
        Assert.True(frame4Floor2Continuous);
        Assert.Equal(RobotFloorStaticBuilder.DefaultFrameBudgetMs, frame4BudgetMs, precision: 6);
    }

    [Fact]
    public void R3_1WaitingForBudgetFloorReportsPendingAndSuppressesFalseCleanFloorReturn()
    {
        DirtGrid grid1F = CreateOpenDirtGrid("1F", 0f, 0f, 4.0f, 4.0f);
        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.40f);

        ShopGame shop = FakeUnityObject.CreateLive<ShopGame>();
        shop.state = new GameState { stage = 3 };
        DepthGame depth = FakeUnityObject.CreateLive<DepthGame>();
        CleanSystem clean = FakeUnityObject.CreateLive<CleanSystem>();
        clean.g = shop;
        clean.d = depth;
        FakeUnityObject.SetField(
            clean,
            nameof(CleanSystem.grids),
            new Dictionary<string, DirtGrid>(StringComparer.Ordinal)
            {
                ["1F"] = grid1F,
                ["2F"] = CreateOpenDirtGrid("2F", 0f, 0f, 4.0f, 4.0f),
            }
        );
        RobotVac robot = CreateBudgetRobot(clean, "1F");
        RobotVac peer = CreateBudgetRobot(clean, "2F");
        var clock = new FloorSliceClock();
        var world = new TestRobotWorld(
            initialPosition: PlanSpace.ToUnity(1.5f, 1.5f, 0.101f),
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            timestamp: clock.Read
        );
        world.AdvanceFrame(Dt);

        RobotFloorMap.InvalidateAll();
        try
        {
            using IDisposable loadingScope = RobotFloorMap.UseLoadingProviderForTest(static () =>
                false
            );
            using IDisposable worldScope = RobotWorld.UseForTest(world);
            // A real slice leaves 0.01 ms less than the minimum grant for the other floor.
            clock.ChargeNextSlice(1.21);
            Assert.False(RobotFloorMap.TryGetGrid(peer, out _, out bool peerPending));
            Assert.True(peerPending);

            bool picked = true;
            RobotVacLifetime.KeepPassable(robot);
            try
            {
                RobotVacRoutes.PickTarget(robot, 0.08f, ref picked);
                RobotVacRoutes.GoHome(robot);
            }
            finally
            {
                RobotVacLifetime.TickFinalizer(robot);
            }

            RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
            Assert.False(picked);
            Assert.True(RobotFloorMap.IsFloorBuildPending(robot));
            Assert.True(runtime.DeferringForFloorBuild);
            Assert.Equal(RobotVac.Mode.Cleaning, robot.mode);

            world.AdvanceFrame(Dt);
            Assert.False(RobotFloorMap.TryGetGrid(peer, out _, out peerPending));
            Assert.True(peerPending);
            Assert.True(RobotFloorMap.TryGetGrid(robot, out RobotFloorGrid? published));
            Assert.NotNull(published);
            Assert.False(RobotFloorMap.IsFloorBuildPending(robot));
        }
        finally
        {
            RobotFloorMap.InvalidateAll();
        }
    }

    private static RobotVac CreateBudgetRobot(CleanSystem clean, string level)
    {
        DepthFixture dock = FakeUnityObject.CreateLive<DepthFixture>();
        dock.record = new FixtureRecord { level = level };
        RobotVac robot = FakeUnityObject.CreateLive<RobotVac>();
        robot.sys = clean;
        robot.dock = dock;
        robot.mode = RobotVac.Mode.Cleaning;
        FakeUnityObject.SetField(robot, nameof(RobotVac.corners), new List<Vector3>());
        FakeUnityObject.SetField(robot, nameof(RobotVac.skip), new Dictionary<int, float>());
        return robot;
    }

    private static DirtGrid CreateOpenDirtGrid(
        string level,
        float originX,
        float originY,
        float widthMeters,
        float heightMeters
    )
    {
        var grid = new DirtGrid(level, originX, originY, widthMeters, heightMeters);
        Array.Fill(grid.floor, true);
        return grid;
    }

    private sealed class FloorSliceClock
    {
        private long _ticks;
        private long _charge;
        private bool _armed;

        internal void ChargeNextSlice(double ms)
        {
            _charge = (long)(ms * Stopwatch.Frequency / 1000.0);
            _armed = true;
        }

        internal long Read()
        {
            long now = _ticks;
            if (_armed)
            {
                _ticks += _charge;
                _armed = false;
            }

            return now;
        }
    }

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct TwoFloorBudgetReplayResult(
        bool BothPublished,
        double MaxCombinedFrameMs,
        int FramesExceedingSingleBudget,
        List<string> ServedOrder
    );

    private static TwoFloorBudgetReplayResult RunTwoFloorBudgetSimulation(
        CooperativeFrameBudget budget,
        double work1FMs,
        double work2FMs
    )
    {
        double remaining1F = work1FMs;
        double remaining2F = work2FMs;
        double maxCombinedFrameMs = 0.0;
        int framesExceedingSingleBudget = 0;
        var servedOrder = new List<string>(32);

        for (int frame = 1; frame <= 100 && (remaining1F > 0.0 || remaining2F > 0.0); frame++)
        {
            double frameTotalMs = 0.0;
            // CleanSystem iterates robots in fixed order: 2F then 1F on every frame.
            if (remaining2F > 0.0)
            {
                frameTotalMs += StepSimulatedFloor(
                    budget,
                    frame,
                    "2F",
                    ref remaining2F,
                    servedOrder
                );
            }

            if (remaining1F > 0.0)
            {
                frameTotalMs += StepSimulatedFloor(
                    budget,
                    frame,
                    "1F",
                    ref remaining1F,
                    servedOrder
                );
            }

            if (frameTotalMs > maxCombinedFrameMs)
            {
                maxCombinedFrameMs = frameTotalMs;
            }

            if (frameTotalMs > RobotFloorStaticBuilder.DefaultFrameBudgetMs + 1e-6)
            {
                framesExceedingSingleBudget++;
            }
        }

        return new TwoFloorBudgetReplayResult(
            BothPublished: remaining1F <= 0.0 && remaining2F <= 0.0,
            MaxCombinedFrameMs: maxCombinedFrameMs,
            FramesExceedingSingleBudget: framesExceedingSingleBudget,
            ServedOrder: servedOrder
        );
    }

    private static double StepSimulatedFloor(
        CooperativeFrameBudget budget,
        int frame,
        string level,
        ref double remainingWorkMs,
        List<string> servedOrder
    )
    {
        if (
            !budget.TryAcquire(
                frame,
                level,
                RobotFloorStaticBuilder.MinSliceBudgetMs,
                out double grantedMs
            )
        )
        {
            return 0.0;
        }

        double spentMs = Math.Min(remainingWorkMs, grantedMs);
        double leftMs = remainingWorkMs - spentMs;
        remainingWorkMs = leftMs <= 1e-9 ? 0.0 : leftMs;
        budget.RecordElapsed(spentMs);
        servedOrder.Add(level);
        if (remainingWorkMs <= 0.0)
        {
            budget.ClearLevel(level);
        }

        return spentMs;
    }
}
