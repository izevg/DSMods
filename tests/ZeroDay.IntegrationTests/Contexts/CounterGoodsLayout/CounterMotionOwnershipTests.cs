using System;
using System.Linq;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;
using static DojinshiShop.ZeroDay.IntegrationTests.CounterIntegrationFixtures;

namespace DojinshiShop.ZeroDay.IntegrationTests;

public sealed class CounterMotionOwnershipTests
{
    [Fact]
    public void ScanWithoutARegisterDoesNotEnterBagging()
    {
        var item = FakeUnityObject.CreateLive<CounterItem>();

        Exception? failure = Record.Exception(() => RegisterGoods.Scan(null, item));

        Assert.Null(failure);
    }

    [Fact]
    public void StoppingCounterMoveBeforeCompletionCancelsPathWithoutStartingSecondLeg()
    {
        using var harness = new CounterRuntimeHarness();
        (GameObject go, _) = harness.CreateGameObject(
            position: new Vector3(0.16f, 0.05f, 0f),
            rotation: Quaternion.identity
        );
        _ = harness.AddComponent<CounterItem>(go);
        Vector3 waypoint = new(0.16f, 0.24f, 0f);
        Vector3 finalPos = new(0.56f, 0.16f, 0f);
        CounterMove move = harness.AddComponent<CounterMove>(go, enabled: true);
        move.to = waypoint;
        move.r1 = Quaternion.identity;
        move.t = 2f / 6f;
        CounterMovePath path = harness.AddComponent<CounterMovePath>(go, enabled: true);
        FakeUnityObject.SetField(path, "_waypointPos", waypoint);
        FakeUnityObject.SetField(path, "_waypointRot", Quaternion.identity);
        FakeUnityObject.SetField(path, "_first", CounterMoveAdapter.Identify(move));
        FakeUnityObject.SetField(path, "_finalPos", finalPos);
        FakeUnityObject.SetField(path, "_finalRot", Quaternion.identity);
        FakeUnityObject.SetField(path, "_secondDuration", 0.26f);
        FakeUnityObject.SetField(path, "_secondLift", 0.14f);

        CounterRuntimeHarness.InvokeCounterMoveStop(go);
        CounterRuntimeHarness.InvokeLateUpdate(path);

        Assert.False(harness.IsEnabled(move));
        Assert.False(harness.IsEnabled(path));
        Assert.Empty(harness.MoveGoCalls);
    }

    [Theory]
    [InlineData(0f, 1f, true)]
    [InlineData(1e-7f, 1f, true)]
    [InlineData(1e-7f, -1f, true)]
    [InlineData(0.001f, 1f, false)]
    public void SecondLegRequiresTheWaypointOrientation(
        float rotationError,
        float sign,
        bool advances
    )
    {
        using var harness = new CounterRuntimeHarness();
        Vector3 waypoint = new(0.16f, 0.24f, 0f);
        Vector3 finalPos = new(0.56f, 0.16f, 0.05f);
        var finalRot = new Quaternion(0f, 0.70710677f, 0f, 0.70710677f);
        (GameObject go, _) = harness.CreateGameObject(
            position: waypoint,
            rotation: new Quaternion(rotationError, 0f, 0f, sign).normalized
        );
        _ = harness.AddComponent<CounterItem>(go);
        CounterMove move = harness.AddComponent<CounterMove>(go, enabled: false);
        move.to = waypoint;
        move.r1 = Quaternion.identity;
        move.t = 1f;
        CounterMovePath path = harness.AddComponent<CounterMovePath>(go, enabled: true);
        FakeUnityObject.SetField(path, "_waypointPos", waypoint);
        FakeUnityObject.SetField(path, "_waypointRot", Quaternion.identity);
        FakeUnityObject.SetField(path, "_first", CounterMoveAdapter.Identify(move));
        FakeUnityObject.SetField(path, "_finalPos", finalPos);
        FakeUnityObject.SetField(path, "_finalRot", finalRot);
        FakeUnityObject.SetField(path, "_secondDuration", 0.26f);
        FakeUnityObject.SetField(path, "_secondLift", 0.14f);

        CounterRuntimeHarness.InvokeLateUpdate(path);

        Assert.False(harness.IsEnabled(path));
        if (!advances)
        {
            Assert.Empty(harness.MoveGoCalls);
            return;
        }

        CounterRuntimeHarness.MoveGoCall launch = Assert.Single(harness.MoveGoCalls);
        Assert.Same(go, launch.Target);
        Assert.Equal(finalPos, launch.To);
        Assert.Equal(finalRot, launch.Rot);
        Assert.Equal(0.26f, launch.Duration);
        Assert.Equal(0f, launch.Delay);
        Assert.Equal(0.14f, launch.Lift);
    }

    [Fact]
    public void ScannedItemCompletesBothLegsAfterOneUlpWaypointRounding()
    {
        using var harness = new CounterRuntimeHarness
        {
            RegisterSurface = SmallTillSurface(),
            RegisterOrigin = new Vector3(-1.175f, 1.03f, -4f),
            RegisterTopY = 1.03f,
            TrackMoveGenerations = true,
            ValidateLaunches = true,
        };
        (GameObject boxGo, CounterItem box) = CreateCheckoutProduct(
            harness,
            0,
            ProductFormat.TcgBox
        );
        (_, CounterItem game) = CreateCheckoutProduct(harness, 1, ProductFormat.Game);
        CheckoutLine[] lines = [new(), new()];
        Register register = CreateRegisterWithSession(CheckoutStep.Scanning, lines, [box, game]);
        CounterRuntimeHarness.InvokeBegin(register);
        AdvanceFrames(harness, 90);

        // The displayed pose one frame into the small till's drag return.
        Vector3 start = new(-1.6631397f, 1.1161922f, -4.2399006f);
        harness.SetPose(boxGo, start, harness.PoseOf(boxGo).Rotation);
        harness.MoveGoCalls.Clear();
        SimulateShippingScan(register, lines, boxGo, box);

        Vector3 waypoint = Assert.Single(harness.MoveGoCalls, call => call.Target == boxGo).To;
        Assert.Equal(MathF.BitDecrement(waypoint.x), Vector3.LerpUnclamped(start, waypoint, 1f).x);

        AdvanceFrames(harness, 55);

        Assert.Equal(2, harness.MoveGoCalls.Count(call => call.Target == boxGo));
        Assert.Equal((box.restPos, box.restRot), harness.PoseOf(boxGo));
        Assert.False(harness.IsEnabled(harness.GetComponent<CounterMove>(boxGo)!));
        Assert.True(CounterRuntimeHarness.HasRegisterState(register));
    }

    [Fact]
    public void DelayedLaunchObservesSurfaceChangesAfterTheInitialPlanWasPublished()
    {
        using var harness = new CounterRuntimeHarness { ValidateLaunches = true };
        (GameObject go, CounterItem item) = CreateCheckoutProduct(harness, 0, ProductFormat.Manga);
        Register register = CreateRegisterWithSession(
            CheckoutStep.Scanning,
            [new CheckoutLine()],
            [item]
        );
        CounterRuntimeHarness.InvokeBegin(register);
        Assert.True(CounterRuntimeHarness.HasRegisterState(register));
        Assert.Single(harness.MoveGoCalls);

        harness.RegisterStandFootprint = new CounterZoneBounds(-1f, 1f, -1f, 1f);
        harness.StepFrame(0.15f);
        harness.StepFrame(0.02f);

        Assert.False(CounterRuntimeHarness.HasRegisterState(register));
        Assert.False(harness.IsEnabled(harness.GetComponent<CounterMove>(go)!));
        Assert.False(register.Session.Lines[0].scanned);
    }

    [Fact]
    public void CancelPathsAndClearDisableTrackedPathsEvenOnInactiveProducts()
    {
        using var harness = new CounterRuntimeHarness();
        (GameObject activeGo, _) = harness.CreateGameObject(active: true);
        Product activeProduct = harness.AddComponent<Product>(activeGo);
        CounterItem activeItem = harness.AddComponent<CounterItem>(activeGo);
        activeItem.line = 0;
        activeItem.product = activeProduct;
        CounterMovePath activePath = harness.AddComponent<CounterMovePath>(activeGo, enabled: true);

        (GameObject inactiveGo, _) = harness.CreateGameObject(active: false);
        CounterMovePath inactivePath = harness.AddComponent<CounterMovePath>(
            inactiveGo,
            enabled: true
        );

        Register register = CreateRegisterWithSession(
            CheckoutStep.Scanning,
            [new CheckoutLine { scanned = true }, new CheckoutLine { scanned = true }],
            [activeItem]
        );
        CounterRuntimeHarness.SeedRegisterState(register, [activePath, inactivePath]);

        CounterRuntimeHarness.InvokeCancelPaths(register);
        CounterRuntimeHarness.InvokeClear(register);

        Assert.False(harness.IsActive(inactiveGo));
        Assert.False(harness.IsEnabled(activePath));
        Assert.False(harness.IsEnabled(inactivePath));
        Assert.False(CounterRuntimeHarness.HasRegisterState(register));
    }
}
