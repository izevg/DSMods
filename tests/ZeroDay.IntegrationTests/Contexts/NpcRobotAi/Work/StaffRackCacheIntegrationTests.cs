using System;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.NpcRobotAi;
using Hshop.Game;
using Hshop.Game.Depth;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class StaffRackCacheIntegrationTests
{
    private delegate Vector3 Approach(StaffAgent staff, StockBox source, out bool racked);

    [Fact]
    public void CachedRackHitChecksOnlyThatRackAndUsesTheCurrentApproach()
    {
        using var fixture = new RackFixture(Vector3.zero);
        fixture.AddRack(Vector3.right * 10f);
        var (rack, _) = fixture.AddRack(Vector3.zero);
        fixture.ApproachBox();
        int before = fixture.Scene.RackSpotChecks;
        fixture.Scene.SetPose(rack, new Vector3(0f, 0.1f, 0f), Quaternion.identity);

        var (point, racked) = fixture.ApproachBox();

        Assert.True(racked);
        Assert.Equal(new Vector3(0f, 0.1f, 0.55f), point);
        Assert.Equal(1, fixture.Scene.RackSpotChecks - before);
    }

    [Fact]
    public void BoxMovedOffRackApproachesItsNewFloorPosition()
    {
        using var fixture = new RackFixture(Vector3.zero);
        fixture.AddRack(Vector3.zero);
        fixture.ApproachBox();
        fixture.MoveBox(new Vector3(2f, 0f, 0f));

        var (point, racked) = fixture.ApproachBox();

        Assert.False(racked);
        Assert.Equal(new Vector3(1.4f, 0f, 0f), point);
    }

    [Fact]
    public void MovingAnUnrackedBoxOntoAnExistingRackInvalidatesTheMiss()
    {
        using var fixture = new RackFixture(Vector3.zero);
        fixture.AddRack(Vector3.right * 2f);
        fixture.ApproachBox();
        fixture.MoveBox(Vector3.right * 2f);

        var (point, racked) = fixture.ApproachBox();

        Assert.True(racked);
        Assert.Equal(new Vector3(2f, 0f, 0.55f), point);
    }

    [Fact]
    public void StationaryBoxUsesTheRackAfterRackLayoutChanges()
    {
        using var fixture = new RackFixture(Vector3.zero);
        var (_, spot) = fixture.AddRack(Vector3.right * 2f);
        fixture.ApproachBox();
        fixture.Scene.SetPose(spot, Vector3.zero, Quaternion.identity);
        fixture.Scene.Frame += 15;

        var (point, racked) = fixture.ApproachBox();

        Assert.True(racked);
        Assert.Equal(new Vector3(0f, 0f, 0.55f), point);
    }

    [Fact]
    public void AddingARackInvalidatesTheCachedMissImmediately()
    {
        using var fixture = new RackFixture(Vector3.zero);
        fixture.ApproachBox();
        fixture.AddRack(Vector3.zero);

        var (point, racked) = fixture.ApproachBox();

        Assert.True(racked);
        Assert.Equal(new Vector3(0f, 0f, 0.55f), point);
    }

    private sealed class RackFixture : IDisposable
    {
        private readonly Approach _approach = CounterRuntimeHarness.GetCompiled<Approach>(
            typeof(StaffRestock),
            "BoxApproach",
            [typeof(StaffAgent), typeof(StockBox), typeof(bool).MakeByRefType()]
        );
        private readonly StorageRack[] _original = StorageRack.All.ToArray();
        private readonly GameObject _boxObject;
        private readonly StaffAgent _staff;
        private readonly StockBox _box;

        internal CounterRuntimeHarness Scene { get; } = new();

        internal RackFixture(Vector3 position)
        {
            StorageRack.All.Clear();
            Scene.Frame = 100;
            (_boxObject, _) = Scene.CreateGameObject(position, Quaternion.identity);
            _box = Scene.AddComponent<StockBox>(_boxObject);
            var (staffObject, _) = Scene.CreateGameObject();
            _staff = Scene.AddComponent<StaffAgent>(staffObject);
        }

        internal (Vector3 Point, bool Racked) ApproachBox()
        {
            Vector3 point = _approach(_staff, _box, out bool racked);
            return (point, racked);
        }

        internal void MoveBox(Vector3 position) =>
            Scene.SetPose(_boxObject, position, Quaternion.identity);

        internal (GameObject Rack, GameObject Spot) AddRack(Vector3 position)
        {
            var (rackObject, _) = Scene.CreateGameObject(position, Quaternion.identity);
            var (spotObject, spot) = Scene.CreateGameObject(position, Quaternion.identity);
            var rack = Scene.AddComponent<StorageRack>(rackObject);
            FakeUnityObject.SetField(
                rack,
                nameof(StorageRack.spots),
                new System.Collections.Generic.List<Transform> { spot }
            );
            StorageRack.All.Add(rack);
            return (rackObject, spotObject);
        }

        public void Dispose()
        {
            StorageRack.All.Clear();
            StorageRack.All.AddRange(_original);
            Scene.Dispose();
        }
    }
}
