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
public sealed class ObstacleRevisionTests
{
    [Fact]
    public void SameColliderMovedAtTheSameProviderRevisionReopensItsPreviousCells()
    {
        RobotFloorGrid grid = SupportedGrid();
        Vector3 start = PlanSpace.ToUnity(0.8f, 0.8f, 0.1f);
        var obstacle = new RobotFloorOverlay.Obstacle(
            23,
            17,
            0,
            Matrix4x4.identity,
            new Bounds(start, new Vector3(0.4f, 0.2f, 0.4f)),
            100
        );
        int previous = RobotFloorOverlay.Publish(grid, [obstacle], "1F", previous: null);
        Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));

        var moved = obstacle with
        {
            Bounds = new Bounds(PlanSpace.ToUnity(2f, 2f, 0.1f), obstacle.Bounds.size),
        };
        int current = RobotFloorOverlay.Publish(grid, [moved], "1F", previous);

        Assert.NotEqual(previous, current);
        Assert.True(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        Assert.False(grid.IsPointWalkable(new Planar(2f, 2f)));
    }

    [Fact]
    public void NativeRackSpotAndPickupRemoveABoxFromTheActualFloorOverlay()
    {
        using var journey = new StockObstacle();

        var states = journey.FollowBox();

        Assert.False(states.Loose);
        Assert.True(states.Racked);
        Assert.True(states.Held);
        Assert.False(states.Released);
        Assert.True(states.Removed);
    }

    [Fact]
    public void IndexedBoxMoveWithoutProviderRevisionMatchesFullScanAndReusesCollection()
    {
        using var bindings = new IndexedOverlayBindings();
        using var journey = new StockObstacle();
        RobotFloorGrid grid = SupportedGrid();
        var index = new RobotObstacleIndex();
        var publication = new RobotObstacleIndex.Publication();
        journey.VerifyIndexed(index, publication, grid, 0);
        Assert.False(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));

        journey.MoveBox(2f, 2f);
        journey.VerifyIndexed(index, publication, grid, 1);

        Assert.True(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        Assert.False(grid.IsPointWalkable(new Planar(2f, 2f)));
        Assert.Equal(1, index.CollectionCount);
    }

    [Fact]
    public void IndexedExternalRackSpotRemovalMatchesFullScan()
    {
        using var bindings = new IndexedOverlayBindings();
        using var journey = new StockObstacle();
        RobotFloorGrid grid = SupportedGrid();
        var index = new RobotObstacleIndex();
        var publication = new RobotObstacleIndex.Publication();
        journey.VerifyIndexed(index, publication, grid, 0);

        journey.AddExternalRack();
        journey.VerifyIndexed(index, publication, grid, 1);

        Assert.True(grid.IsPointWalkable(new Planar(0.8f, 0.8f)));
        Assert.Equal(1, index.CollectionCount);
    }

    [Fact]
    public void StockBoxWithoutCarryableIsIneligibleForPermanentWallCells()
    {
        using var journey = new StockObstacle();
        var admits = CounterRuntimeHarness.GetCompiled<Func<Collider, bool>>(
            typeof(RobotFloorStaticBuilder),
            "IsStaticWallCollider",
            [typeof(Collider)]
        );

        Assert.False(admits(journey.Solid));
    }

    private sealed class StockObstacle : IDisposable
    {
        private static readonly Vector3 Position = PlanSpace.ToUnity(0.8f, 0.8f, 0.1f);
        private static readonly Planar Cell = new(0.8f, 0.8f);
        private readonly CounterRuntimeHarness _scene = new();
        private readonly RobotFloorGrid _grid = SupportedGrid();
        private readonly DepthGame _depth = FakeUnityObject.CreateLive<DepthGame>();
        private readonly GameObject _object;
        private readonly StockBox _box;
        private readonly Func<RobotFloorGrid, DepthGame, string, int?, int> _publish =
            CounterRuntimeHarness.GetCompiled<Func<RobotFloorGrid, DepthGame, string, int?, int>>(
                typeof(RobotFloorOverlay),
                nameof(RobotFloorOverlay.Refresh),
                [typeof(RobotFloorGrid), typeof(DepthGame), typeof(string), typeof(int?)]
            );
        private int? _revision;
        private StorageRack? _rack;

        internal Collider Solid { get; }

        internal StockObstacle()
        {
            (_object, _) = _scene.CreateGameObject(Position);
            _box = _scene.AddComponent<StockBox>(_object);
            _scene.AddBox(_object, new Bounds(Vector3.zero, new Vector3(0.4f, 0.2f, 0.4f)));
            Solid = _scene.GetComponent<BoxCollider>(_object)!;
            StockBox.Live.Add(_box);
        }

        internal void MoveBox(float x, float z) =>
            _scene.SetPose(_object, PlanSpace.ToUnity(x, z, 0.1f), Quaternion.identity);

        internal void VerifyIndexed(
            RobotObstacleIndex index,
            RobotObstacleIndex.Publication publication,
            RobotFloorGrid grid,
            int frame
        ) => VerifyAgainstFullScan(_depth, grid, index, publication, frame);

        internal Transform AddExternalRack()
        {
            (GameObject rack, _) = _scene.CreateGameObject();
            (_, Transform spot) = _scene.CreateGameObject(Position);
            _rack = _scene.AddComponent<StorageRack>(rack);
            FakeUnityObject.SetField(
                _rack,
                nameof(StorageRack.spots),
                new List<Transform> { spot }
            );
            StorageRack.All.Add(_rack);
            return spot;
        }

        internal (bool Loose, bool Racked, bool Held, bool Released, bool Removed) FollowBox()
        {
            bool loose = Walkable();
            (GameObject rack, _) = _scene.CreateGameObject();
            (_, Transform spot) = _scene.CreateGameObject(Position);
            _rack = _scene.AddComponent<StorageRack>(rack);
            FakeUnityObject.SetField(
                _rack,
                nameof(StorageRack.spots),
                new List<Transform> { spot }
            );
            StorageRack.All.Add(_rack);
            var slotOf = CounterRuntimeHarness.GetCompiled<Func<StorageRack, StockBox, Transform?>>(
                typeof(StorageRack),
                nameof(StorageRack.SpotOf),
                [typeof(StockBox)]
            );
            Assert.Same(spot, slotOf(_rack, _box));
            var stored = CounterRuntimeHarness.GetCompiled<Func<StockBox, bool>>(
                typeof(RobotFloorOverlay),
                "IsStored",
                [typeof(StockBox)]
            );
            Assert.True(stored(_box));
            bool racked = Walkable();
            StorageRack.All.Remove(_rack);
            Carryable carry = _scene.AddComponent<Carryable>(_object);
            carry.IsHeld = true;
            bool held = Walkable();
            carry.IsHeld = false;
            bool released = Walkable();
            StockBox.Live.Remove(_box);
            return (loose, racked, held, released, Walkable());
        }

        private bool Walkable()
        {
            _revision = _publish(_grid, _depth, "1F", _revision);
            return _grid.IsPointWalkable(Cell);
        }

        public void Dispose()
        {
            StockBox.Live.Remove(_box);
            if (_rack != null)
            {
                StorageRack.All.Remove(_rack);
            }
            _scene.Dispose();
        }
    }
}
