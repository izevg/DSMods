using System;
using System.Runtime.CompilerServices;
using DojinshiShop.ModsBase.TestKit.Unity;
using DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;
using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;
using Hshop;
using Hshop.Game;
using UnityEngine;
using Xunit;

namespace DojinshiShop.ZeroDay.IntegrationTests;

[Collection("StaticGameState")]
public sealed class CounterSceneClearanceTests
{
    [Fact]
    public void ProviderTcgBoxIncludesTheOffsetSolidOnItsTransformedChild()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject go, Transform root) = scene.CreateGameObject();
        CounterItem item = scene.AddComponent<CounterItem>(go);
        item.product = scene.AddComponent<Product>(go);
        item.product.format = ProductFormat.TcgBox;
        scene.AddRenderer(
            go,
            FakeUnityObject.CreateLive<MeshRenderer>(),
            new Bounds(Vector3.zero, Vector3.one * 0.1f),
            true,
            true
        );
        (GameObject childObject, Transform child) = scene.CreateGameObject(
            new Vector3(0.35f, 0f, 0f),
            new Quaternion(0f, 0.7071068f, 0f, 0.7071068f)
        );
        scene.SetParent(child, root);
        scene.AddBox(childObject, new Bounds(Vector3.zero, new Vector3(0.2f, 0.2f, 0.5f)));

        var read = CounterRuntimeHarness.GetCompiled<Func<CounterItem, CounterProductGeometry>>(
            typeof(CounterProductGeometry),
            nameof(CounterProductGeometry.Read),
            [typeof(CounterItem)]
        );
        CounterProductGeometry measured = read(item);

        Assert.True(measured.IsValid);
        Assert.Equal(0.65f, measured.Spec.Width, precision: 4);
        Assert.Equal(0.20f, measured.Spec.Depth, precision: 4);
    }

    [Fact]
    public void StandaloneBagStandRootIsAnObstacle()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject tabletop, Transform unit) = scene.CreateGameObject();
        scene.AddBox(tabletop, new Bounds(new Vector3(0f, -0.1f, 0f), new Vector3(1f, 0.2f, 0.8f)));
        (GameObject stand, Transform standRoot) = scene.CreateGameObject(new Vector3(0.3f, 0f, 0f));
        scene.SetName(standRoot, "BagStand");
        scene.AddBox(stand, new Bounds(new Vector3(0f, 0.06f, 0f), new Vector3(0.1f, 0.12f, 0.1f)));

        CounterPropObstacle obstacle = Assert.Single(ReadSurface(unit, stand)!.Obstacles);

        Assert.Equal("BagStand", obstacle.Name);
        Assert.Equal(0.25f, obstacle.MinX, precision: 4);
        Assert.Equal(0.35f, obstacle.MaxX, precision: 4);
    }

    [Fact]
    public void MovingAnExternalStandReplacesTheCachedProjectionAndThenReusesIt()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject tabletop, Transform unit) = scene.CreateGameObject();
        scene.AddBox(tabletop, new Bounds(new Vector3(0f, -0.1f, 0f), new Vector3(1f, 0.2f, 0.8f)));
        (GameObject stand, Transform standRoot) = scene.CreateGameObject(new Vector3(0.2f, 0f, 0f));
        scene.SetName(standRoot, "BagStand");
        scene.AddBox(stand, new Bounds(new Vector3(0f, 0.06f, 0f), new Vector3(0.1f, 0.12f, 0.1f)));
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        FakeUnityObject.SetField(register, "bagStand", stand);
        var read = CounterRuntimeHarness.GetCompiled<Func<Register, Transform, CounterSurface?>>(
            typeof(CounterSceneReader),
            "MeasureUnit",
            [typeof(Register), typeof(Transform)]
        );
        CounterSurface original = Assert.IsType<CounterSurface>(read(register, unit));

        scene.SetPose(stand, new Vector3(0.35f, 0f, 0f), Quaternion.identity);
        CounterSurface changed = Assert.IsType<CounterSurface>(read(register, unit));

        Assert.NotSame(original, changed);
        Assert.Equal(0.30f, Assert.Single(changed.Obstacles).MinX, precision: 4);
        Assert.Same(changed, read(register, unit));
    }

    [Fact]
    public void TriggerOnlyTabletopDoesNotProvideSupport()
    {
        using var scene = new CounterRuntimeHarness();
        (GameObject tabletop, Transform unit) = scene.CreateGameObject();
        scene.AddBox(
            tabletop,
            new Bounds(new Vector3(0f, -0.1f, 0f), new Vector3(1f, 0.2f, 0.8f)),
            isTrigger: true
        );

        Assert.Null(ReadSurface(unit, null));
    }

    private static CounterSurface? ReadSurface(Transform unit, GameObject? stand)
    {
        var register = (Register)RuntimeHelpers.GetUninitializedObject(typeof(Register));
        FakeUnityObject.SetField(register, "bagStand", stand);
        var read = CounterRuntimeHarness.GetCompiled<Func<Register, Transform, CounterSurface?>>(
            typeof(CounterSceneReader),
            "MeasureUnit",
            [typeof(Register), typeof(Transform)]
        );
        return read(register, unit);
    }
}
