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
public sealed class RobotTopologyReplayTests
{
    [Fact]
    public void B3LooseBoxDetourAndTopologyRevisionBumpClearsTemporaryExclusions()
    {
        var grid1F = new DirtGrid("1F", 0f, 0f, 6.4f, 11.8f);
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

        // Start at (-0.80, 0.10, -10.20) -> plan (0.80, 10.20), box at plan (0.80, 9.35), dirt at plan (0.80, 8.36).
        floorGrid.MarkObstacleRect(0.60f, 9.15f, 1.00f, 9.55f);
        Assert.True(grid1F.CellOf(0.80f, 8.36f, out int dcx, out int dcy));
        int targetBx = dcx / DirtGrid.Block;
        int targetBy = dcy / DirtGrid.Block;
        int targetBlock = targetBy * grid1F.BlocksW + targetBx;
        SeedBlock(grid1F, targetBx, targetBy, dirtValue: 0.40f);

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

        Vector3 start = new(-0.80f, 0.101f, -10.20f);
        var world = new TestRobotWorld(
            initialPosition: start,
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: static (_, _) => true,
            injectedGrid: floorGrid
        );

        bool picked = false;
        using (RobotWorld.UseForTest(world))
        {
            RobotVacRoutes.PickTarget(robot, 0.08f, ref picked);
            Assert.True(picked);
            Assert.True(robot.corners.Count >= 2, "Expected multi-leg detour around box.");
            Assert.Equal(0, robot.blockedSkips);

            // Simulate temporary skip, then box moves (BeginDynamicOverlay bumps revision).
            robot.skip[targetBlock] = world.TimeSeconds + 60f;
            RobotVacState.GetOrCreateState(robot).MarkTargetBlockFailed(floorGrid.Revision);

            bool pickedWhileBlocked = false;
            RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedWhileBlocked);
            Assert.False(pickedWhileBlocked);

            floorGrid.BeginDynamicOverlay();
            bool pickedAfterMove = false;
            RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedAfterMove);
            Assert.True(pickedAfterMove);
            Assert.Empty(robot.skip);
        }
    }

    [Fact]
    public void B3MidRouteObstructionReroutesCleaningDetourBeforeBlacklistingBlock()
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

        // Robot at plan (2.0, 1.0), dirt block directly ahead at plan (2.0, 2.5).
        Assert.True(grid1F.CellOf(2.0f, 2.5f, out int dcx, out int dcy));
        int targetBx = dcx / DirtGrid.Block;
        int targetBy = dcy / DirtGrid.Block;
        int targetBlock = targetBy * grid1F.BlocksW + targetBx;
        SeedBlock(grid1F, targetBx, targetBy, dirtValue: 0.40f);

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

        Vector3 start = PlanSpace.ToUnity(2.0f, 1.0f, 0.101f);
        Vector3 blockerCenter = PlanSpace.ToUnity(2.0f, 1.6f, 0.101f);
        bool boxDropped = false;

        var world = new TestRobotWorld(
            initialPosition: start,
            initialRotation: Quaternion.identity,
            initialTime: InitialClockSeconds,
            canRoll: (_, to) => !boxDropped || Vector3.Distance(to, blockerCenter) > 0.35f,
            injectedGrid: floorGrid
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        bool picked = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref picked);
        Assert.True(picked);
        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
        Assert.Equal(targetBlock, runtime.TargetBlockId);

        // Drop a dynamic obstacle box in front of the robot mid-route (bumping topology revision).
        boxDropped = true;
        floorGrid.BeginDynamicOverlay();
        floorGrid.MarkObstacleRect(1.80f, 1.40f, 2.20f, 1.80f);

        bool finished = false;
        for (int tick = 0; tick < 600; tick++)
        {
            world.AdvanceFrame(Dt);
            if (RobotDrive.Advance(robot, runtime, Dt, reverse: false))
            {
                finished = true;
                break;
            }
        }

        Assert.True(finished, "Robot failed to detour around mid-route dropped box.");
        Assert.Equal(0, robot.blockedSkips);
        Assert.Empty(robot.skip);
    }

    [Fact]
    public void R2_2ParkingPreservesSkipTopologyRevisionSoBoxRemovalClearsStaleSkipBeforeTtl()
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

        int targetBlock = 6 * grid1F.BlocksW + 6;
        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.40f);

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
            injectedGrid: floorGrid
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        bool initialPick = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref initialPick);
        Assert.True(initialPick);

        // Fail -> record skip -> Park -> box moves IMMEDIATELY (no intermediate PickTarget).
        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
        runtime.MarkTargetBlockFailed(floorGrid.Revision, floorGrid);
        robot.skip[targetBlock] = world.TimeSeconds + 60f;
        robot.mode = RobotVac.Mode.Docked;
        RobotVacLifetime.Parked(robot);

        floorGrid.BeginDynamicOverlay();
        bool pickedAfterBoxMoved = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedAfterBoxMoved);

        Assert.True(pickedAfterBoxMoved);
        Assert.Empty(robot.skip);
        Assert.Equal(targetBlock, runtime.TargetBlockId);
    }

    [Fact]
    public void R2_2ParkingRetainsSkipTimeoutWhenBlockingBoxDoesNotMove()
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

        int targetBlock = 6 * grid1F.BlocksW + 6;
        SeedBlock(grid1F, bx: 6, by: 6, dirtValue: 0.40f);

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
            injectedGrid: floorGrid
        );

        using IDisposable _ = RobotWorld.UseForTest(world);
        bool initialPick = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref initialPick);
        Assert.True(initialPick);

        RobotRuntime runtime = RobotVacState.GetOrCreateState(robot);
        runtime.MarkTargetBlockFailed(floorGrid.Revision, floorGrid);
        robot.skip[targetBlock] = world.TimeSeconds + 60f;
        robot.mode = RobotVac.Mode.Docked;
        RobotVacLifetime.Parked(robot);

        bool pickedWhileStillBlocked = false;
        RobotVacRoutes.PickTarget(robot, 0.08f, ref pickedWhileStillBlocked);

        Assert.False(pickedWhileStillBlocked);
        Assert.True(robot.skip.ContainsKey(targetBlock));
    }

    [Fact]
    public void N1CleanSystemOnDestroyEvictsOnlyDestroyedOwnerFromFloorMapCache()
    {
        CleanSystem oldClean = FakeUnityObject.CreateLive<CleanSystem>();
        CleanSystem newClean = FakeUnityObject.CreateLive<CleanSystem>();
        RobotFloorGrid grid = BuildOpenFloorGrid(0f, 0f, 16, 16);

        RobotFloorMap.InvalidateAll();
        try
        {
            RobotFloorMap.RegisterOwnerForTest(oldClean, "1F", grid);
            RobotFloorMap.RegisterOwnerForTest(newClean, "1F", grid);
            Assert.True(RobotFloorMap.HasCachedOwner(oldClean));
            Assert.True(RobotFloorMap.HasCachedOwner(newClean));

            RobotDockPatches.AfterCleanDestroy(oldClean);

            Assert.False(RobotFloorMap.HasCachedOwner(oldClean));
            Assert.True(RobotFloorMap.HasCachedOwner(newClean));
        }
        finally
        {
            RobotFloorMap.InvalidateAll();
        }
    }
}
