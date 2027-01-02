using System;
using System.Collections.Generic;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using DojinshiShop.ZeroDay.Domain.NpcRobotAi;
using Hshop;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.ObstacleOverlayReplayTests;
using Planar = System.Numerics.Vector2;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class ObstacleDifferentialReplayTests
{
    private static readonly Vector3 InitialPos = PlanSpace.ToUnity(0.6f, 0.6f, 0.1f);
    private static readonly Vector3 MovedPos = PlanSpace.ToUnity(1.4f, 1.4f, 0.1f);
    private static readonly Bounds BoxBounds = new(Vector3.zero, new Vector3(0.30f, 0.20f, 0.30f));

    [Fact]
    public void ForcedVerifyDetectsSilentFixtureMoveAndClearsOldCells()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);
        Assert.False(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));

        rig.Scene.SetPose(rig.FixtureGo, MovedPos, Quaternion.identity);
        rig.Verify(frame: 1, force: true);

        Assert.True(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void ForcedVerifyDetectsDisabledFixtureInPlace()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);

        rig.Scene.SetActive(rig.FixtureGo, false);
        rig.Verify(frame: 1, force: true);

        Assert.True(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
    }

    [Fact]
    public void ForcedVerifyDetectsEqualCountFixtureReplacement()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);

        (GameObject replacementGo, _) = rig.Scene.CreateGameObject(MovedPos);
        DepthFixture replacement = rig.Scene.AddComponent<DepthFixture>(replacementGo);
        replacement.original = true;
        rig.Scene.AddBox(replacementGo, BoxBounds);
        rig.Depth.fixtures.all[0] = replacement;

        rig.Verify(frame: 1, force: true);

        Assert.True(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void ForcedVerifyDetectsAddedSecondBoxColliderOnExistingFixture()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);

        rig.Scene.AddBox(rig.FixtureGo, new Bounds(MovedPos - InitialPos, BoxBounds.size));
        rig.Verify(frame: 1, force: true);

        Assert.False(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void UnforcedPeriodicSweepDetectsSilentFixtureMoveAtFrame100()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);

        rig.Scene.SetPose(rig.FixtureGo, MovedPos, Quaternion.identity);
        rig.Verify(frame: 100, force: false);

        Assert.True(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void GlobalMarkDirtyDetectsMovedChildColliderWithSameColliderIdentity()
    {
        using var rig = new DifferentialRig();
        (GameObject childGo, Transform childTransform) = rig.Scene.CreateGameObject(
            PlanSpace.ToUnity(1.0f, 0.6f, 0.1f)
        );
        rig.Scene.AddBox(childGo, BoxBounds);
        rig.Scene.SetParent(childTransform, rig.FixtureRoot);
        rig.Verify(frame: 0, force: false);
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.0f, 0.6f)));

        rig.Scene.SetPose(childGo, MovedPos, Quaternion.identity);
        rig.Index.MarkDirty(owner: null, recollect: false);
        rig.Verify(frame: 1, force: false);

        Assert.True(rig.Grid.IsPointWalkable(new Planar(1.0f, 0.6f)));
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void StructuralChildUnderNonRootShelfSlotIsRetainedAtInitialPublish()
    {
        using var rig = new DifferentialRig();
        (GameObject slotGo, Transform slotTransform) = rig.Scene.CreateGameObject(InitialPos);
        rig.Scene.AddComponent<ShelfSlot>(slotGo);
        rig.Scene.SetParent(slotTransform, rig.FixtureRoot);

        (GameObject structuralGo, Transform structuralTransform) = rig.Scene.CreateGameObject(
            MovedPos
        );
        rig.Scene.AddBox(structuralGo, BoxBounds);
        rig.Scene.SetParent(structuralTransform, slotTransform);

        rig.Verify(frame: 0, force: false);

        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void ForcedVerifyDetectsRackSpotMovedOntoStationaryUnparentedBoxAtSameRackCount()
    {
        using var rig = new DifferentialRig();
        (GameObject boxGo, _) = rig.Scene.CreateGameObject(MovedPos);
        StockBox box = rig.Scene.AddComponent<StockBox>(boxGo);
        rig.Scene.AddBox(boxGo, BoxBounds);
        StockBox.Live.Add(box);

        (GameObject rackGo, _) = rig.Scene.CreateGameObject();
        (GameObject spotGo, Transform spot) = rig.Scene.CreateGameObject(
            PlanSpace.ToUnity(0.2f, 1.6f, 0.1f)
        );
        StorageRack rack = rig.Scene.AddComponent<StorageRack>(rackGo);
        FakeUnityObject.SetField(rack, nameof(StorageRack.spots), new List<Transform> { spot });
        StorageRack.All.Add(rack);
        try
        {
            rig.Verify(frame: 0, force: false);
            Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));

            rig.Scene.SetPose(spotGo, MovedPos, Quaternion.identity);
            rig.Verify(frame: 1, force: true);

            Assert.True(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
        }
        finally
        {
            StockBox.Live.Remove(box);
            StorageRack.All.Remove(rack);
        }
    }

    [Fact]
    public void NavMeshVersionBumpDetectsAddedSecondColliderOnSameTransform()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);

        rig.Scene.AddBox(rig.FixtureGo, new Bounds(MovedPos - InitialPos, BoxBounds.size));
        int nextVersion = ShopNavMesh.Version + 1;
        FakeUnityObject.SetStaticProperty(
            typeof(ShopNavMesh),
            nameof(ShopNavMesh.Version),
            nextVersion
        );

        rig.Verify(frame: 1, force: false);

        Assert.False(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    [Fact]
    public void PositiveControlsGlobalNotificationFrame100ForceAndNavBumpMoveMatchFullScan()
    {
        using var rig = new DifferentialRig();
        rig.Verify(frame: 0, force: false);

        // Control 1: move root with global notification.
        rig.Scene.SetPose(rig.FixtureGo, MovedPos, Quaternion.identity);
        rig.Index.MarkDirty(owner: null, recollect: false);
        rig.Verify(frame: 1, force: false);
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));

        // Control 2: silently move then force at frame 100.
        rig.Scene.SetPose(rig.FixtureGo, InitialPos, Quaternion.identity);
        rig.Verify(frame: 100, force: true);
        Assert.False(rig.Grid.IsPointWalkable(new Planar(0.6f, 0.6f)));

        // Control 3: move existing fixture and bump ShopNavMesh.Version.
        rig.Scene.SetPose(rig.FixtureGo, MovedPos, Quaternion.identity);
        FakeUnityObject.SetStaticProperty(
            typeof(ShopNavMesh),
            nameof(ShopNavMesh.Version),
            ShopNavMesh.Version + 1
        );
        rig.Verify(frame: 101, force: false);
        Assert.False(rig.Grid.IsPointWalkable(new Planar(1.4f, 1.4f)));
    }

    private sealed class DifferentialRig : IDisposable
    {
        private readonly IndexedOverlayBindings _bindings = new();

        internal CounterRuntimeHarness Scene { get; } = new();
        internal DepthGame Depth { get; }
        internal GameObject FixtureGo { get; }
        internal Transform FixtureRoot { get; }
        internal RobotFloorGrid Grid { get; } = SupportedGrid();
        internal RobotObstacleIndex Index { get; } = new();
        internal RobotObstacleIndex.Publication Publication { get; } = new();

        internal DifferentialRig()
        {
            (FixtureGo, FixtureRoot) = Scene.CreateGameObject(InitialPos);
            DepthFixture fixture = Scene.AddComponent<DepthFixture>(FixtureGo);
            fixture.original = true;
            Scene.AddBox(FixtureGo, BoxBounds);
            Depth = FakeUnityObject.CreateLive<DepthGame>();
            Depth.fixtures = new FixtureRegistry(Depth);
            Depth.fixtures.all.Add(fixture);
        }

        internal void Verify(int frame, bool force)
        {
            Index.Verify(Depth, frame, force);
            Publication.Refresh(Index, Grid, "1F", force: false);
            RobotFloorGrid full = SupportedGrid();
            var scan = CounterRuntimeHarness.GetCompiled<
                Func<RobotFloorGrid, DepthGame, string, int?, int>
            >(
                typeof(RobotFloorOverlay),
                nameof(RobotFloorOverlay.Refresh),
                [typeof(RobotFloorGrid), typeof(DepthGame), typeof(string), typeof(int?)]
            );
            scan(full, Depth, "1F", null);

            for (int y = 0; y < full.Height; y++)
            {
                for (int x = 0; x < full.Width; x++)
                {
                    Assert.Equal(full.IsSolidObstacle(x, y), Grid.IsSolidObstacle(x, y));
                    Assert.Equal(full.IsWalkable(x, y), Grid.IsWalkable(x, y));
                }
            }
        }

        public void Dispose()
        {
            Scene.Dispose();
            _bindings.Dispose();
        }
    }
}
