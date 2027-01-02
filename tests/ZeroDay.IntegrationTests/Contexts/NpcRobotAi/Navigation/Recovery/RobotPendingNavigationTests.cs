using System;
using System.Diagnostics;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop.Game;
using Hshop.Game.Cleaning;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.RobotReplayFixtures;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("RobotProductionReplay")]
public sealed class RobotPendingNavigationTests
{
    [Fact]
    public void MoppedDetourDuringRebuildReturnsWithoutDrivingToTheOldTarget()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();
        replay.MopTarget();

        replay.Tick(120);

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.DetourPending);
        Assert.Equal(-1, replay.State.TargetBlockId);
    }

    [Fact]
    public void InvalidTargetReleasesInFlightDetourAndReturnsOnCleanFloor()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        bool pending = replay.State.DetourPending;
        replay.State.TargetBlockId = -1;
        replay.MopTarget();

        replay.Tick(120);

        Assert.True(pending);
        Assert.False(replay.State.DetourPending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void DrivePublishesFloorEvenWhileWaitingForDetour()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();

        replay.DriveNextFrame();

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.False(replay.BuildPending);
        Assert.Equal(replay.Start, replay.World.Position);
    }

    [Fact]
    public void RevertedRebuildReleasesDetourAndPursuesOtherDirtyBlock()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();
        replay.RestoreOriginalStage();
        replay.MopTarget(0.03f);
        SeedBlock(replay.Dirt, 5, 6, 0.40f);

        replay.Tick(90);

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.DetourPending);
        Assert.Equal(RobotVac.Mode.Cleaning, replay.Robot.mode);
        Assert.Equal(6 * replay.Dirt.BlocksW + 5, replay.State.TargetBlockId);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void MoppedPickResumesAfterRebuildWithoutLeavingAnOrphanedJob()
    {
        using var replay = new NavigationReplay();
        replay.StartPick();
        bool deferred = replay.State.DeferringForDirtRoute && replay.State.HasPendingRoute;
        replay.BeginRebuild();
        bool building = replay.BuildPending;
        replay.MopTarget();

        replay.Tick(10);

        Assert.True(deferred && building);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.DeferringForDirtRoute);
        Assert.False(replay.State.DeferringForFloorBuild);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
    }

    [Fact]
    public void ReturnRetrySurvivesRevertedRebuildAndDrivesTowardExit()
    {
        using var replay = new NavigationReplay();
        RobotVacRoutes.GoHome(replay.Robot);
        replay.BeginRebuild();
        bool waiting = replay.State.ReturnPath.Pending && replay.BuildPending;
        replay.RestoreOriginalStage();

        replay.Tick(90);

        Assert.True(waiting);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.ReturnPath.Pending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void CleaningJobWithoutDeferralResumesInsteadOfBlockingDrive()
    {
        using var replay = new NavigationReplay();
        replay.StartPick();
        replay.State.DeferringForDirtRoute = false;
        bool pending = replay.State.HasPendingRoute;

        replay.Tick(90);

        Assert.True(pending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(9 * replay.Dirt.BlocksW + 9, replay.State.TargetBlockId);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void BlockedDecorDetourAbandonsMoppedTargetAndEscapesClearanceMargin()
    {
        using var replay = new NavigationReplay(nearDecor: true);
        replay.StartBlockedDrive();
        bool blockedDetour =
            replay.State.DetourPending
            && !replay.World.IsWalkablePosition(replay.Robot, replay.Start);
        replay.MopTarget();

        replay.Tick(90);

        Assert.True(blockedDetour);
        Assert.False(replay.State.DetourPending);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.True(replay.World.IsWalkablePosition(replay.Robot, replay.World.Position));
        Assert.Equal(0, replay.Robot.blockedSkips);
    }

    [Fact]
    public void PickDuringRebuildReleasesOldDetourBeforeGridPublication()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();

        replay.StartPick();

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.True(replay.State.DeferringForFloorBuild);
        Assert.False(replay.State.DetourPending);
        Assert.False(replay.State.DeferringForDirtRoute);
        Assert.False(replay.State.HasPendingRoute);
    }

    [Fact]
    public void MissingDirtSourceDuringBuildCannotStrandDetourOrFloor()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();
        replay.Robot.sys.grids.Clear();

        replay.Tick(120);

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.DetourPending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.True(replay.State.ReturnPath.Pending);
    }

    [Fact]
    public void ReturningWithoutRetryFlagReclaimsItsCooperativeRoute()
    {
        using var replay = new NavigationReplay();
        RobotVacRoutes.GoHome(replay.Robot);
        bool pending = replay.State.HasPendingRoute;
        replay.State.ReturnPath.Clear();

        replay.Tick(90);

        Assert.True(pending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.False(replay.State.ReturnPath.Pending);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void MoppedDetourWithRevertedBuildAndStaleReturnFlagDoesNotStayInCleaning()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();
        replay.RestoreOriginalStage();
        replay.State.ReturnPath.Delay(InitialClockSeconds);
        replay.MopTarget();

        replay.Tick(360);

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.DetourPending);
        Assert.False(replay.State.ReturnPath.Pending);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void StandaloneDriveReclaimsAnUnownedPickBeforeMoving()
    {
        using var replay = new NavigationReplay();
        replay.StartPick();
        replay.State.DeferringForDirtRoute = false;
        bool pending = replay.State.HasPendingRoute;

        replay.DriveNextFrame();

        Assert.True(pending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(9 * replay.Dirt.BlocksW + 9, replay.State.TargetBlockId);
        Assert.Equal(replay.Start, replay.World.Position);
    }

    [Fact]
    public void LiveDetourKeepsItsTargetAfterStageRestoresTheWalkableGrid()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();
        replay.RestoreOriginalStage();

        replay.Tick(90);

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.False(replay.State.DetourPending);
        Assert.Equal(9 * replay.Dirt.BlocksW + 9, replay.State.TargetBlockId);
        Assert.Equal(RobotVac.Mode.Cleaning, replay.Robot.mode);
        Assert.NotEqual(replay.Start, replay.World.Position);
        Assert.Empty(replay.Robot.skip);
    }

    [Fact]
    public void MoppedTargetBeforeFirstDetourIsNotBlacklistedByBlockedDrive()
    {
        using var replay = new NavigationReplay(nearDecor: true);
        replay.State.TargetBlockId = 9 * replay.Dirt.BlocksW + 9;
        replay.MopTarget();

        replay.Tick(120);

        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.Equal(0, replay.Robot.blockedSkips);
        Assert.Empty(replay.Robot.skip);
    }

    [Fact]
    public void PublishedFloorLetsMoppedDetourReachAnotherDirtyBlock()
    {
        using var replay = new NavigationReplay();
        replay.StartDetour();
        replay.BeginRebuild();
        replay.MopTarget();
        SeedBlock(replay.Dirt, 5, 6, 0.4f);

        bool published = replay.DriveOnRebuiltFloor();

        Assert.True(replay.StartedDetourDuringBuild);
        Assert.True(published);
        Assert.False(replay.State.DetourPending);
        Assert.Equal(RobotVac.Mode.Cleaning, replay.Robot.mode);
        Assert.Equal(6 * replay.Dirt.BlocksW + 5, replay.State.TargetBlockId);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void PublishedFloorLetsPendingReturnDriveTowardExit()
    {
        using var replay = new NavigationReplay();
        RobotVacRoutes.GoHome(replay.Robot);
        replay.BeginRebuild();
        bool waiting = replay.State.ReturnPath.Pending && replay.BuildPending;

        bool published = replay.DriveOnRebuiltFloor();

        Assert.True(waiting);
        Assert.True(published);
        Assert.Equal(RobotVac.Mode.Returning, replay.Robot.mode);
        Assert.False(replay.State.ReturnPath.Pending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.NotEqual(replay.Start, replay.World.Position);
    }

    [Fact]
    public void DockedOrphanCannotStarveBuildOrLaunchWithEmptyCharge()
    {
        using var replay = new NavigationReplay();
        replay.StartPick();
        replay.Robot.mode = RobotVac.Mode.Docked;
        replay.Robot.charge = 0f;
        replay.State.DeferringForDirtRoute = false;
        replay.BeginRebuild();
        bool orphanDuringBuild = replay.BuildPending && replay.State.HasPendingRoute;

        replay.Tick(3);

        Assert.True(orphanDuringBuild);
        Assert.False(replay.BuildPending);
        Assert.False(replay.State.HasPendingRoute);
        Assert.Equal(RobotVac.Mode.Docked, replay.Robot.mode);
        Assert.Equal(0f, replay.Robot.charge);
    }

    private sealed class NavigationReplay : IDisposable
    {
        private readonly IDisposable _worldScope;
        private readonly IDisposable _loadingScope;
        private long _ticks;
        private long _interval = Stopwatch.Frequency / 500;

        internal DirtGrid Dirt { get; } = new("1F", 0f, 0f, 4f, 4f);
        internal Vector3 Start { get; } = PlanSpace.ToUnity(0.8f, 0.8f, 0.101f);
        internal RobotVac Robot { get; }
        internal RobotRuntime State { get; }
        internal TestRobotWorld World { get; }
        internal bool BuildPending => RobotFloorMap.IsFloorBuildPending(Robot);
        internal bool StartedDetourDuringBuild { get; private set; }

        internal NavigationReplay(bool nearDecor = false)
        {
            Array.Fill(Dirt.floor, true);
            SeedBlock(Dirt, 9, 9, 0.4f);
            Robot = CreateReplayRobot(
                Dirt,
                RobotVac.Mode.Cleaning,
                [PlanSpace.ToUnity(2.4f, 2.4f, 0.101f)]
            );
            Robot.sys.g = FakeUnityObject.CreateLive<ShopGame>();
            Robot.sys.g.state = new GameState { stage = 1 };
            Robot.sys.d = FakeUnityObject.CreateLive<DepthGame>();
            RobotFloorGrid grid = BuildOpenFloorGrid(Dirt.x0, Dirt.y0, Dirt.w, Dirt.h);
            RobotFloorMap.RegisterPublishedLevelForTest(
                Robot.sys,
                Robot.sys.g,
                Robot.sys.d,
                1,
                "1F",
                grid
            );
            if (nearDecor)
            {
                grid.MarkObstacleRect(0.95f, 0.50f, 1.25f, 1.20f);
            }

            World = new TestRobotWorld(
                Start,
                Quaternion.identity,
                InitialClockSeconds,
                static (_, _) => true,
                injectedGrid: nearDecor ? grid : null,
                parkPose: PlanSpace.ToUnity(0.50f, 3f, 0.101f),
                enforceGridEscapeInCanRoll: nearDecor,
                dockRotation: Quaternion.identity,
                realDockLaneCheck: true,
                timestamp: () => _ticks += _interval
            );
            _loadingScope = RobotFloorMap.UseLoadingProviderForTest(static () => false);
            _worldScope = RobotWorld.UseForTest(World);
            State = RobotVacState.GetOrCreateState(Robot);
        }

        internal void StartDetour()
        {
            State.TargetBlockId = 9 * Dirt.BlocksW + 9;
            RobotFloorMap.TryRerouteCleaningDetour(Robot, State, Start, Robot.corners[0], true);
        }

        internal void StartBlockedDrive()
        {
            State.TargetBlockId = 9 * Dirt.BlocksW + 9;
            for (int i = 0; i < 90 && !State.DetourPending; i++)
            {
                World.AdvanceFrame(Dt);
                RobotDrive.Advance(Robot, State, Dt, reverse: false);
            }
        }

        internal void StartPick() => RobotFloorMap.TryPickNearestDirt(Robot, State, 0.08f);

        internal void BeginRebuild()
        {
            World.AdvanceFrame(Dt);
            Robot.sys.g.state.stage = 2;
            RobotFloorMap.TryGetGrid(Robot, out _);
            StartedDetourDuringBuild =
                BuildPending && State.DetourPending && !State.DeferringForFloorBuild;
        }

        internal void RestoreOriginalStage() => Robot.sys.g.state.stage = 1;

        internal void MopTarget(float remaining = 0f) => SeedBlock(Dirt, 9, 9, remaining);

        internal void DriveNextFrame()
        {
            _interval = 0;
            World.AdvanceFrame(Dt);
            RobotDrive.Advance(Robot, State, Dt, reverse: false);
        }

        internal bool DriveOnRebuiltFloor()
        {
            DriveNextFrame();
            if (
                BuildPending
                || !RobotFloorMap.TryGetGrid(Robot, out RobotFloorGrid? grid)
                || grid == null
            )
            {
                return false;
            }

            // The headless DepthGame has no physics sampler. Supply floor support
            // only after the real incremental builder has published its new grid.
            PopulateOpenFloor(grid);
            Tick(90);
            return true;
        }

        internal void Tick(int count)
        {
            _interval = 0;
            for (int frame = 0; frame < count; frame++)
            {
                World.AdvanceFrame(Dt);
                try
                {
                    RobotVacLifetime.KeepPassable(Robot);
                    bool arrived =
                        Robot.mode != RobotVac.Mode.Docked
                        && RobotDrive.Advance(Robot, State, Dt, reverse: false);
                    if (arrived && Robot.mode == RobotVac.Mode.Cleaning)
                    {
                        bool picked = false;
                        RobotVacRoutes.PickTarget(Robot, 0.08f, ref picked);
                        if (!picked)
                        {
                            RobotVacRoutes.GoHome(Robot);
                        }
                    }
                }
                finally
                {
                    RobotVacLifetime.TickFinalizer(Robot);
                }
            }
        }

        public void Dispose()
        {
            _worldScope.Dispose();
            _loadingScope.Dispose();
            RobotFloorMap.EvictOwner(Robot.sys);
        }
    }
}
