using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CheckoutRevisionTests
{
    [Fact]
    public void DelayedScanTracksTheOccupiedOriginInAdditionToItsDestination()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject();
        CounterMove move = scene.AddComponent<CounterMove>(go);
        move.dur = 0.32f;
        move.delay = 0.15f;
        CounterItem item = scene.AddComponent<CounterItem>(go);
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        CounterItemSpec spec = new(0, CounterItemKind.FlatBase, 0.1f, 0.1f, 0.01f);
        CounterPlacement origin = CounterPlacement.FromPose(spec, 0.15f, 0f, 0f, 0f);
        CounterPlacement destination = CounterPlacement.FromPose(spec, 0.6f, 0f, 0f, 0f);

        var obstacles = CounterRuntimeHarness.ReadDelayedOrigins(
            register,
            item,
            origin,
            destination
        );

        Assert.Equal(origin, Assert.Single(obstacles));
    }

    [Fact]
    public void ChangedLocalMeshBoundsAtTheSameScaleReleaseThePreviousBasketLayout()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, _) = scene.CreateGameObject();
        Product product = scene.AddComponent<Product>(go);
        product.format = ProductFormat.Goods;
        CounterItem item = scene.AddComponent<CounterItem>(go);
        item.product = product;
        MeshRenderer renderer = FakeUnityObject.CreateLive<MeshRenderer>();
        scene.AddRenderer(
            go,
            renderer,
            new Bounds(Vector3.zero, new Vector3(0.1f, 0.1f, 0.04f)),
            enabled: true,
            active: true
        );
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        var session = new CheckoutSession();
        item.register = register;
        session.Add("custom-goods", "Synthetic goods", 200, 100, 0);
        FakeUnityObject.SetField(register, "<Session>k__BackingField", session);
        FakeUnityObject.SetField(
            register,
            nameof(Register.items),
            new System.Collections.Generic.List<CounterItem> { item }
        );
        CounterRuntimeHarness.InvokeBegin(register);
        Assert.True(CounterRuntimeHarness.HasRegisterState(register));

        scene.SetRendererBounds(
            renderer,
            new Bounds(Vector3.zero, new Vector3(0.28f, 0.1f, 0.09f))
        );
        Assert.True(session.Scan(item.line));
        CounterRuntimeHarness.InvokeScan(register, item);

        Assert.False(CounterRuntimeHarness.HasRegisterState(register));
        Assert.Single(session.Lines, line => line.scanned);
    }

    [Fact]
    public void BlockedBasketLeavesBothGoodsAndReceiptUntouched()
    {
        using var checkout = new Basket(0.10f);
        checkout.Scene.RegisterStandFootprint = new CounterZoneBounds(-1f, 1f, -1f, 1f);

        CounterRuntimeHarness.InvokeBegin(checkout.Register);

        checkout.AssertDeclinedBeforeMoving();
    }

    [Fact]
    public void PartialBasketLeavesBothGoodsAndReceiptUntouched()
    {
        using var checkout = new Basket(0.40f);

        CounterRuntimeHarness.InvokeBegin(checkout.Register);

        checkout.AssertDeclinedBeforeMoving();
    }

    [Fact]
    public void GeometryChangeAfterScanRestoresTheRemainingGoodAndKeepsTheNativeSale()
    {
        using var checkout = new Basket(0.10f);
        checkout.Begin();
        checkout.Scene.SetRendererBounds(
            checkout.Renderers[0],
            new Bounds(Vector3.zero, Vector3.one * 0.23f)
        );

        checkout.ScanFirst();

        checkout.AssertRecoveredFirstSale();
    }

    [Fact]
    public void PropChangeDuringTheFirstDropDelayRestoresBothGoodsBeforeLaunch()
    {
        using var checkout = new Basket(0.10f);
        checkout.Scene.ValidateLaunches = true;
        checkout.Begin();
        checkout.Scene.RegisterStandFootprint = new CounterZoneBounds(-1f, 1f, -1f, 1f);

        checkout.Scene.StepFrame(0.15f);
        checkout.Scene.StepFrame(0.02f);

        checkout.AssertRestoredBeforeLaunch();
    }

    [Fact]
    public void ForeignRotationDuringDropDelayRelinquishesLayoutWithoutSnappingTheGood()
    {
        using var checkout = new Basket(0.10f);
        checkout.Begin();
        checkout.Scene.ValidateLaunches = true;
        var edited = checkout.EditShownPose(0, Vector3.zero);

        checkout.Scene.StepFrame(0.15f);
        checkout.Scene.StepFrame(0.02f);

        Assert.False(CounterRuntimeHarness.HasRegisterState(checkout.Register));
        Assert.Equal(edited, checkout.ShownPose(0));
    }

    [Fact]
    public void ReleasingAnIdleBasketPreservesTheForeignPositionAndRotation()
    {
        using var checkout = new Basket(0.10f);
        checkout.Begin();
        for (int frame = 0; frame < 50; frame++)
        {
            checkout.Scene.StepFrame(0.02f);
        }
        var edited = checkout.EditShownPose(1, new Vector3(0.08f, 0.15f, 0.03f));

        CounterRuntimeHarness.InvokeClear(checkout.Register);

        Assert.Equal(edited, checkout.ShownPose(1));
        Assert.False(CounterRuntimeHarness.HasRegisterState(checkout.Register));
    }

    [Fact]
    public void DuplicateItemRowInvalidatesTheBasketWithOneRealSale()
    {
        using var checkout = new Basket(0.10f);
        checkout.Begin();
        checkout.Register.items[1] = checkout.Items[0];

        checkout.ScanFirst();

        checkout.AssertRecoveredFirstSale();
    }

    [Fact]
    public void ReplacingASessionLineWithTheSameProductIdInvalidatesTheBasket()
    {
        using var checkout = new Basket(0.10f);
        checkout.Begin();
        CheckoutSession session = checkout.Register.Session;
        session.Lines[1] = new CheckoutLine { productId = session.Lines[1].productId };

        checkout.ScanFirst();

        checkout.AssertRecoveredFirstSale();
    }

    [Fact]
    public void AliasedCheckoutLinesDeclineTheBasketBeforeAnyPoseWrite()
    {
        using var checkout = new Basket(0.10f);
        List<CheckoutLine> lines = checkout.Register.Session.Lines;
        lines[1] = lines[0];

        CounterRuntimeHarness.InvokeBegin(checkout.Register);

        checkout.AssertDeclinedBeforeMoving();
    }

    [Fact]
    public void AliasingLinesAfterBeginRelinquishesTheBasketWithoutAnotherScan()
    {
        using var checkout = new Basket(0.10f);
        checkout.Scene.ValidateLaunches = true;
        checkout.Begin();
        List<CheckoutLine> lines = checkout.Register.Session.Lines;
        lines[1] = lines[0];

        checkout.Scene.StepFrame(0.15f);
        checkout.Scene.StepFrame(0.02f);

        checkout.AssertRestoredBeforeLaunch();
    }

    private sealed class Basket : System.IDisposable
    {
        private static readonly Vector3 Left = new(-0.3f, 0.08f, 0f);
        private static readonly Vector3 Right = new(0.3f, 0.08f, 0f);

        internal CounterRuntimeHarness Scene { get; } = new();
        internal Register Register { get; } =
            (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        internal CounterItem[] Items { get; }
        internal MeshRenderer[] Renderers { get; } = new MeshRenderer[2];

        internal Basket(float width)
        {
            var session = new CheckoutSession();
            session.Add("figure", "Figure", 200, 100, 0);
            session.Add("figure", "Figure", 200, 100, 0);
            Items = [Add(0, Left, width), Add(1, Right, width)];
            FakeUnityObject.SetField(Register, "<Session>k__BackingField", session);
            FakeUnityObject.SetField(
                Register,
                nameof(Register.items),
                new List<CounterItem>(Items)
            );
        }

        private CounterItem Add(int line, Vector3 pose, float width)
        {
            (GameObject go, _) = Scene.CreateGameObject(pose);
            Product product = Scene.AddComponent<Product>(go);
            product.format = ProductFormat.FigureLoose;
            var item = Scene.AddComponent<CounterItem>(go);
            item.register = Register;
            item.product = product;
            item.line = line;
            (item.restPos, item.restRot) = (pose, Quaternion.identity);
            MeshRenderer renderer = Renderers[line] = FakeUnityObject.CreateLive<MeshRenderer>();
            Scene.AddRenderer(
                go,
                renderer,
                new Bounds(Vector3.zero, new Vector3(width, 0.13f, width)),
                enabled: true,
                active: true
            );
            _objects[line] = go;
            return item;
        }

        private readonly GameObject[] _objects = new GameObject[2];

        internal (Vector3 Position, Quaternion Rotation) ShownPose(int line) =>
            Scene.PoseOf(_objects[line]);

        internal (Vector3 Position, Quaternion Rotation) EditShownPose(int line, Vector3 offset)
        {
            var pose = (ShownPose(line).Position + offset, new Quaternion(0f, 0f, 1f, 0f));
            Scene.SetPose(_objects[line], pose.Item1, pose.Item2);
            return pose;
        }

        internal void Begin()
        {
            CounterRuntimeHarness.InvokeBegin(Register);
            Assert.True(CounterRuntimeHarness.HasRegisterState(Register));
            Assert.NotEqual(Right, Items[1].restPos);
        }

        internal void ScanFirst()
        {
            Assert.True(Register.Session.Scan(0));
            CounterRuntimeHarness.InvokeScan(Register, Items[0]);
        }

        internal void AssertDeclinedBeforeMoving()
        {
            Assert.False(CounterRuntimeHarness.HasRegisterState(Register));
            Assert.Empty(Scene.MoveGoCalls);
            AssertRestoredBeforeLaunch();
        }

        internal void AssertRestoredBeforeLaunch()
        {
            Assert.False(CounterRuntimeHarness.HasRegisterState(Register));
            Assert.Equal(Left, Items[0].restPos);
            Assert.Equal(Left, Scene.PoseOf(_objects[0]).Position);
            Assert.Equal(Right, Items[1].restPos);
            Assert.Equal(Right, Scene.PoseOf(_objects[1]).Position);
            Assert.All(Register.Session.Lines, line => Assert.False(line.scanned));
            Assert.Equal(0, Register.Session.Total);
        }

        internal void AssertRecoveredFirstSale()
        {
            Assert.False(CounterRuntimeHarness.HasRegisterState(Register));
            Assert.Equal(Right, Items[1].restPos);
            Assert.Equal(Right, Scene.PoseOf(_objects[1]).Position);
            Assert.False(Scene.IsEnabled(Scene.GetComponent<CounterMove>(_objects[1])!));
            Assert.Single(Register.Session.Lines, line => line.scanned);
            Assert.Equal(200, Register.Session.Total);
        }

        public void Dispose() => Scene.Dispose();
    }
}
